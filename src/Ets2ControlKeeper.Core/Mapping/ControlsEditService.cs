using Ets2ControlKeeper.Core.Backups;
using Ets2ControlKeeper.Core.Game;
using Ets2ControlKeeper.Core.Models;
using Ets2ControlKeeper.Core.Sii;
using Ets2ControlKeeper.Core.Utilities;

namespace Ets2ControlKeeper.Core.Mapping;

/// <summary>Grava as alterações do mapeador com backup automático, escrita atômica, validação e rollback em caso de falha.</summary>
public sealed class ControlsEditService
{
    private readonly BackupStore _backupStore;
    private readonly IGameProcessProbe _gameProbe;

    public ControlsEditService(BackupStore backupStore, IGameProcessProbe gameProbe)
    {
        _backupStore = backupStore;
        _gameProbe = gameProbe;
    }

    public ControlsEditResult Apply(ControlsEditPlan plan, DateTimeOffset? now = null)
    {
        if (!plan.HasChanges)
        {
            return new ControlsEditResult(false, plan, null, Array.Empty<string>());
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

        string controlsPath = Path.Combine(targetDirectory, "controls.sii");
        string? currentHash = TextFile.TryComputeSha256(controlsPath);
        if (!string.Equals(currentHash, plan.SourceHash, StringComparison.OrdinalIgnoreCase))
        {
            throw new ApplyConflictException(
                "O controls.sii do perfil mudou depois que as alterações foram preparadas. Recarregue o perfil e tente novamente.");
        }

        // Recheca logo antes de criar o backup para não deixar lixo se o jogo abriu durante a revisão.
        if (_gameProbe.IsRunning())
        {
            throw new GameRunningException();
        }

        BackupManifest manifest = _backupStore.CreateBackup(
            "Mapear controles",
            null,
            string.Empty,
            plan.Summary,
            plan.Target,
            [new BackupTarget(BackupScope.Profile, "controls.sii", controlsPath)],
            now);

        try
        {
            if (_gameProbe.IsRunning())
            {
                throw new GameRunningException();
            }

            ControlsDocument generated = ControlsParser.Parse(plan.NewControlsText);
            if (generated.Version != plan.ResultingControlsVersion)
            {
                throw new InvalidDataException("Versão do controls.sii gerado não corresponde ao esperado.");
            }

            TextFile.WriteTextAtomic(controlsPath, plan.NewControlsText);
            string readBack = TextFile.ReadText(controlsPath);
            if (!string.Equals(readBack, plan.NewControlsText, StringComparison.Ordinal))
            {
                throw new InvalidDataException("controls.sii não confere após a gravação.");
            }

            ControlsDocument written = ControlsParser.Parse(readBack);
            if (written.Version != plan.ResultingControlsVersion
                || written.Lines.Count != generated.Lines.Count
                || written.DeclaredLineCount != generated.DeclaredLineCount)
            {
                throw new InvalidDataException("A estrutura do controls.sii mudou após a gravação.");
            }

            foreach (BindingChange change in plan.ChangedBindings)
            {
                ControlsLine? line = written.Find("mix", change.Action);
                if (line is null || !string.Equals(line.Expression, change.NewExpression, StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"O binding da ação '{change.Action}' não confere após a gravação.");
                }
            }

            foreach (AxisChange change in plan.ChangedAxisBindings)
            {
                ControlsLine? line = written.Find("input", change.InputName);
                if (line is null || !string.Equals(line.Expression, change.NewExpression, StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"O eixo da função '{change.InputName}' não confere após a gravação.");
                }
            }
        }
        catch (Exception ex)
        {
            string rollbackNote;
            try
            {
                RollbackFromBackup(manifest);
                rollbackNote = "O controls.sii foi restaurado ao estado anterior.";
            }
            catch (Exception rollbackEx)
            {
                rollbackNote = $"A restauração automática falhou ({rollbackEx.Message}). Use o backup '{manifest.Id}' na aba Backups.";
            }

            if (ex is GameRunningException)
            {
                throw new GameRunningException();
            }

            throw new ApplyFailedException($"Falha ao gravar as alterações do mapeador. {rollbackNote}", ex);
        }

        return new ControlsEditResult(true, plan, manifest, ["controls.sii"]);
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
