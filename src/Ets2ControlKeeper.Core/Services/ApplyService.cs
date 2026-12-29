using Ets2ControlKeeper.Core.Backups;
using Ets2ControlKeeper.Core.Game;
using Ets2ControlKeeper.Core.Models;
using Ets2ControlKeeper.Core.Sii;
using Ets2ControlKeeper.Core.Utilities;

namespace Ets2ControlKeeper.Core.Services;

/// <summary>Aplica um plano com backup automático, escrita atômica, validação e rollback em caso de falha.</summary>
public sealed class ApplyService
{
    private readonly BackupStore _backupStore;
    private readonly IGameProcessProbe _gameProbe;

    public ApplyService(BackupStore backupStore, IGameProcessProbe gameProbe)
    {
        _backupStore = backupStore;
        _gameProbe = gameProbe;
    }

    public ApplyResult Apply(ApplyPlan plan, DateTimeOffset? now = null)
    {
        if (!plan.HasChanges)
        {
            return new ApplyResult(false, plan, null, Array.Empty<string>());
        }

        if (_gameProbe.IsRunning())
        {
            throw new GameRunningException();
        }

        string targetDirectory = Path.GetFullPath(plan.Target.DirectoryPath);
        if (!Directory.Exists(targetDirectory))
        {
            throw new ApplyConflictException("A pasta do perfil destino não existe mais. Atualize a lista de perfis e tente novamente.");
        }

        VerifySourceFilesUnchanged(plan);

        // Recheca logo antes de criar o backup para não deixar lixo se o jogo abriu durante a prévia.
        if (_gameProbe.IsRunning())
        {
            throw new GameRunningException();
        }

        string controlsPath = Path.Combine(targetDirectory, "controls.sii");
        string localPath = Path.Combine(targetDirectory, "config_local.cfg");
        string homeConfigPath = Path.Combine(Path.GetFullPath(plan.Target.HomePath), "config.cfg");

        var backupTargets = new List<BackupTarget>();
        if (plan.ControlsWillBeWritten)
        {
            backupTargets.Add(new BackupTarget(BackupScope.Profile, "controls.sii", controlsPath));
        }

        if (plan.ConfigLocalWillBeWritten)
        {
            backupTargets.Add(new BackupTarget(BackupScope.Profile, "config_local.cfg", localPath));
        }

        if (plan.ConfigCfgWillBeWritten)
        {
            backupTargets.Add(new BackupTarget(BackupScope.Home, "config.cfg", homeConfigPath));
        }

        BackupManifest manifest = _backupStore.CreateBackup(
            "Aplicar preset",
            plan.Preset.Id,
            plan.Preset.Name,
            plan.StrategyLabel,
            plan.Target,
            backupTargets,
            now);

        var written = new List<string>();
        try
        {
            if (_gameProbe.IsRunning())
            {
                throw new GameRunningException();
            }

            if (plan.ControlsWillBeWritten)
            {
                ControlsDocument document = ControlsParser.Parse(plan.NewControlsText);
                if (document.Version != plan.ResultingControlsVersion)
                {
                    throw new InvalidDataException("Versão do controls.sii gerado não corresponde ao esperado.");
                }

                TextFile.WriteTextAtomic(controlsPath, plan.NewControlsText);
                string readBack = TextFile.ReadText(controlsPath);
                if (!string.Equals(readBack, plan.NewControlsText, StringComparison.Ordinal))
                {
                    throw new InvalidDataException("controls.sii não confere após a gravação.");
                }

                ControlsParser.Parse(readBack);
                written.Add("controls.sii");
            }

            if (plan.ConfigLocalWillBeWritten)
            {
                if (plan.NewConfigLocalText is null)
                {
                    throw new InvalidDataException("Conteúdo de config_local.cfg ausente no plano.");
                }

                TextFile.WriteTextAtomic(localPath, plan.NewConfigLocalText);
                string readBack = TextFile.ReadText(localPath);
                if (!string.Equals(readBack, plan.NewConfigLocalText, StringComparison.Ordinal))
                {
                    throw new InvalidDataException("config_local.cfg não confere após a gravação.");
                }

                written.Add("config_local.cfg");
            }

            if (plan.ConfigCfgWillBeWritten)
            {
                if (plan.NewConfigText is null)
                {
                    throw new InvalidDataException("Conteúdo de config.cfg ausente no plano.");
                }

                TextFile.WriteTextAtomic(homeConfigPath, plan.NewConfigText);
                string readBack = TextFile.ReadText(homeConfigPath);
                if (!string.Equals(readBack, plan.NewConfigText, StringComparison.Ordinal))
                {
                    throw new InvalidDataException("config.cfg não confere após a gravação.");
                }

                written.Add("config.cfg");
            }
        }
        catch (Exception ex)
        {
            string rollbackNote;
            try
            {
                RollbackFromBackup(manifest);
                rollbackNote = "Os arquivos foram restaurados ao estado anterior.";
            }
            catch (Exception rollbackEx)
            {
                rollbackNote = $"A restauração automática falhou ({rollbackEx.Message}). Use o backup '{manifest.Id}' na aba Backups.";
            }

            if (ex is GameRunningException)
            {
                throw new GameRunningException();
            }

            throw new ApplyFailedException($"Falha ao aplicar o preset. {rollbackNote}", ex);
        }

        return new ApplyResult(true, plan, manifest, written);
    }

    public RestoreResult RestoreBackup(BackupManifest manifest, DateTimeOffset? now = null)
    {
        if (_gameProbe.IsRunning())
        {
            throw new GameRunningException();
        }

        BackupStore.ValidateManifest(manifest, manifest.Id);
        if (!Directory.Exists(manifest.TargetProfileDirectory))
        {
            throw new ApplyConflictException(
                $"A pasta do perfil '{manifest.TargetProfileName}' não existe mais em '{manifest.TargetProfileDirectory}'.");
        }

        if (!Directory.Exists(manifest.HomeDirectory))
        {
            throw new ApplyConflictException($"A pasta do jogo não existe mais em '{manifest.HomeDirectory}'.");
        }

        var targets = new List<BackupTarget>();
        foreach (BackupFileEntry entry in manifest.Files)
        {
            if (entry.ExistedBefore)
            {
                _ = _backupStore.GetBackupFilePath(manifest, entry);
            }

            targets.Add(new BackupTarget(entry.Scope, entry.FileName, BackupStore.ResolveDestinationPath(manifest, entry)));
        }

        var safetyTarget = new Ets2Profile(
            manifest.TargetProfileFolder,
            manifest.TargetProfileName,
            manifest.TargetProfileKind,
            manifest.TargetProfileDirectory,
            manifest.HomeDirectory,
            false,
            false,
            null,
            null,
            false,
            null);

        BackupManifest safetyBackup = _backupStore.CreateBackup(
            "Antes de restaurar backup",
            manifest.PresetId,
            manifest.PresetName,
            $"Restauração do backup de {manifest.CreatedAtUtc.ToLocalTime():dd/MM/yyyy HH:mm}",
            safetyTarget,
            targets,
            now);

        var restored = new List<string>();
        try
        {
            if (_gameProbe.IsRunning())
            {
                throw new GameRunningException();
            }

            foreach (BackupFileEntry entry in manifest.Files)
            {
                string destination = BackupStore.ResolveDestinationPath(manifest, entry);
                if (entry.ExistedBefore)
                {
                    string backupFilePath = _backupStore.GetBackupFilePath(manifest, entry);
                    byte[] originalBytes = File.ReadAllBytes(backupFilePath);
                    TextFile.WriteBytesAtomic(destination, originalBytes);
                    byte[] readBack = File.ReadAllBytes(destination);
                    if (!readBack.AsSpan().SequenceEqual(originalBytes))
                    {
                        throw new InvalidDataException($"{entry.FileName} não confere após a restauração.");
                    }

                    restored.Add(entry.FileName);
                }
                else if (File.Exists(destination))
                {
                    File.Delete(destination);
                    restored.Add($"{entry.FileName} (removido)");
                }
            }
        }
        catch (Exception ex)
        {
            string rollbackNote;
            try
            {
                RollbackFromBackup(safetyBackup);
                rollbackNote = "O estado anterior à restauração foi mantido.";
            }
            catch (Exception rollbackEx)
            {
                rollbackNote = $"A restauração automática falhou ({rollbackEx.Message}). Use o backup '{safetyBackup.Id}' na aba Backups.";
            }

            if (ex is GameRunningException)
            {
                throw new GameRunningException();
            }

            throw new ApplyFailedException($"Falha ao restaurar o backup. {rollbackNote}", ex);
        }

        return new RestoreResult(true, manifest, safetyBackup, restored);
    }

    private static void VerifySourceFilesUnchanged(ApplyPlan plan)
    {
        foreach (KeyValuePair<string, string?> sourceHash in plan.SourceHashes)
        {
            string? currentHash = TextFile.TryComputeSha256(sourceHash.Key);
            if (!string.Equals(currentHash, sourceHash.Value, StringComparison.OrdinalIgnoreCase))
            {
                throw new ApplyConflictException(
                    "Os arquivos do perfil ou do jogo mudaram depois que a prévia foi aberta. Feche a prévia e calcule novamente antes de aplicar.");
            }
        }
    }

    private void RollbackFromBackup(BackupManifest manifest)
    {
        foreach (BackupFileEntry entry in manifest.Files)
        {
            string destination = BackupStore.ResolveDestinationPath(manifest, entry);
            if (entry.ExistedBefore)
            {
                string backupFilePath = _backupStore.GetBackupFilePath(manifest, entry);
                TextFile.WriteBytesAtomic(destination, File.ReadAllBytes(backupFilePath));
            }
            else if (File.Exists(destination))
            {
                File.Delete(destination);
            }
        }
    }
}
