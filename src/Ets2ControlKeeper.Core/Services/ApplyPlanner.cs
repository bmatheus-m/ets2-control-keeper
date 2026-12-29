using Ets2ControlKeeper.Core.Config;
using Ets2ControlKeeper.Core.Models;
using Ets2ControlKeeper.Core.Sii;
using Ets2ControlKeeper.Core.Utilities;

namespace Ets2ControlKeeper.Core.Services;

/// <summary>Calcula o que será alterado antes de escrever qualquer arquivo. Não grava nada.</summary>
public sealed class ApplyPlanner
{
    public ApplyPlan BuildPlan(
        ControlPreset preset,
        string presetControlsText,
        Ets2Profile target,
        IReadOnlyList<InputDeviceInfo> currentDevices,
        bool includeDrivingSettings,
        bool gameRunning,
        string? deviceScanError = null)
    {
        string targetDirectory = Path.GetFullPath(target.DirectoryPath);
        string homeDirectory = Path.GetFullPath(target.HomePath);
        if (!Directory.Exists(targetDirectory))
        {
            throw new PresetValidationException($"A pasta do perfil '{target.Name}' não existe mais.");
        }

        ControlsDocument presetDocument;
        try
        {
            presetDocument = ControlsParser.Parse(presetControlsText);
        }
        catch (ControlsFormatException ex)
        {
            throw new PresetValidationException($"O controls.sii do preset '{preset.Name}' está inválido: {ex.Message}");
        }

        var warnings = new List<string>();
        if (!string.IsNullOrWhiteSpace(deviceScanError))
        {
            warnings.Add($"Não foi possível consultar os dispositivos DirectInput ({deviceScanError}). Os GUIDs do preset foram mantidos.");
        }

        ControlsRemapResult remap = ControlsRemapper.Remap(presetDocument, currentDevices, preset.Devices);
        ControlsDocument remappedPreset = ControlsParser.Parse(remap.Text);

        foreach (DeviceRemapStatus status in remap.Devices)
        {
            if (string.IsNullOrWhiteSpace(deviceScanError))
            {
                if (status.Status == RemapStatus.NotFound)
                {
                    warnings.Add(
                        $"Dispositivo {status.Slot} ({status.DisplayName}) não está conectado. O GUID original foi mantido; os controles desse dispositivo podem não funcionar até reconectá-lo.");
                }
                else if (status.Status == RemapStatus.Ambiguous)
                {
                    warnings.Add(
                        $"Há {status.CandidateCount} dispositivos conectados com o mesmo ID de produto de {status.DisplayName} ({status.Slot}). O GUID não foi atualizado automaticamente para evitar ligar o dispositivo errado.");
                }
            }
        }

        string controlsPath = Path.Combine(targetDirectory, "controls.sii");
        bool targetControlsExists = File.Exists(controlsPath);
        string? targetControlsRaw = null;
        ControlsDocument? targetControlsDoc = null;
        string? targetControlsError = null;

        if (targetControlsExists)
        {
            try
            {
                targetControlsRaw = TextFile.ReadText(controlsPath);
                targetControlsDoc = ControlsParser.Parse(targetControlsRaw);
            }
            catch (Exception ex) when (ex is ControlsFormatException or IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException)
            {
                targetControlsError = ex.Message;
            }
        }

        ApplyStrategy strategy;
        string strategyLabel;
        string newControlsText;
        string controlsSummary;
        int changedControlsCount = 0;
        int skippedPresetKeys = 0;
        bool overlayMode = false;

        if (!targetControlsExists)
        {
            strategy = ApplyStrategy.NewFile;
            strategyLabel = "Arquivo completo — perfil sem controls.sii";
            newControlsText = remap.Text;
            controlsSummary = $"Criar controls.sii (versão {presetDocument.Version}, {presetDocument.DeclaredLineCount} linhas)";
        }
        else if (targetControlsDoc is null)
        {
            strategy = ApplyStrategy.ReplaceInvalid;
            strategyLabel = "Substituir arquivo — controls.sii do destino inválido";
            newControlsText = remap.Text;
            controlsSummary = "Substituir controls.sii inválido pelo arquivo do preset";
            warnings.Add(
                $"O controls.sii do perfil destino não pôde ser lido ({targetControlsError}). Ele será substituído pelo preset; uma cópia do arquivo atual será guardada no backup.");
        }
        else if (targetControlsDoc.Version == presetDocument.Version)
        {
            strategy = ApplyStrategy.ReplaceSameVersion;
            strategyLabel = "Substituir arquivo — mesma versão do jogo";
            newControlsText = remap.Text;
            changedControlsCount = CountDifferentKeys(targetControlsDoc, remappedPreset);
            controlsSummary = changedControlsCount == 0
                ? $"Substituir controls.sii (versão {presetDocument.Version}) — idêntico ao destino"
                : $"Substituir controls.sii (versão {presetDocument.Version}) — {changedControlsCount} de {remappedPreset.Lines.Count} bindings diferentes";
        }
        else
        {
            strategy = ApplyStrategy.OverlayDifferentVersion;
            strategyLabel = $"Sobrepor por chave — destino v{targetControlsDoc.Version}, preset v{presetDocument.Version}";
            ControlsOverlayResult overlay = BuildOverlay(targetControlsDoc, remappedPreset);
            newControlsText = overlay.Text;
            changedControlsCount = overlay.ChangedCount;
            skippedPresetKeys = overlay.SkippedKeys.Count;
            overlayMode = true;
            controlsSummary =
                $"Sobrepor por chave (destino v{targetControlsDoc.Version}, preset v{presetDocument.Version}) — {overlay.ChangedCount} alteradas, {overlay.EqualCount} iguais, {overlay.SkippedKeys.Count} ignoradas";
            if (skippedPresetKeys > 0)
            {
                warnings.Add(
                    $"{skippedPresetKeys} bindings do preset não existem nesta versão do jogo e foram ignorados (a estrutura do arquivo destino foi preservada).");
            }
        }

        _ = overlayMode;

        int resultingControlsVersion = strategy == ApplyStrategy.OverlayDifferentVersion && targetControlsDoc is not null
            ? targetControlsDoc.Version
            : presetDocument.Version;

        if (strategy is ApplyStrategy.ReplaceSameVersion or ApplyStrategy.OverlayDifferentVersion)
        {
            // Garante que a saída continua sendo um controls.sii válido antes de oferecer o plano.
            ControlsDocument validated = ControlsParser.Parse(newControlsText);
            if (validated.Version != resultingControlsVersion)
            {
                throw new InvalidOperationException("Falha de consistência ao gerar o controls.sii.");
            }
        }

        bool controlsWillBeWritten = !targetControlsExists
                                     || targetControlsRaw is null
                                     || !string.Equals(newControlsText, targetControlsRaw, StringComparison.Ordinal);

        // config_local.cfg (por perfil)
        string localPath = Path.Combine(targetDirectory, "config_local.cfg");
        bool targetLocalExists = File.Exists(localPath);
        string? targetLocalRaw = null;
        if (targetLocalExists)
        {
            try
            {
                targetLocalRaw = TextFile.ReadText(localPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException)
            {
                throw new PresetValidationException($"Não foi possível ler o config_local.cfg do perfil destino: {ex.Message}");
            }
        }

        ConfigOverlayResult? localOverlay = null;
        string? newLocalText = null;
        bool localWillBeWritten = false;
        var localChanges = new List<KeyChange>();
        string localSummary;

        if (preset.LocalSettings.Count == 0)
        {
            localSummary = "Preset sem chaves de câmbio/pedais.";
        }
        else
        {
            localOverlay = ConfigFile.Overlay(targetLocalRaw, preset.LocalSettings, "config_local.cfg", "\r\n");
            newLocalText = localOverlay.Text;
            localChanges = localOverlay.Changes.ToList();
            localWillBeWritten = !targetLocalExists || !string.Equals(newLocalText, targetLocalRaw, StringComparison.Ordinal);
            if (!targetLocalExists)
            {
                localSummary = $"Criar config_local.cfg com {localChanges.Count} chaves de câmbio/pedais";
            }
            else if (localOverlay.AddedCount == 0 && localOverlay.ChangedCount == 0)
            {
                localSummary = "Já está igual ao preset";
            }
            else
            {
                localSummary = $"{localOverlay.ChangedCount} alteradas, {localOverlay.AddedCount} adicionadas, {localOverlay.EqualCount} iguais";
            }
        }

        // config.cfg (global, opcional e somente chaves de aids de condução)
        string homeConfigPath = Path.Combine(homeDirectory, "config.cfg");
        var drivingChanges = new List<KeyChange>();
        string? newConfigText = null;
        bool drivingWillBeWritten = false;
        string drivingSummary;

        if (!includeDrivingSettings || preset.DrivingSettings.Count == 0)
        {
            drivingSummary = !includeDrivingSettings
                ? "Não incluir ajustes de condução"
                : "Preset sem ajustes de condução";
        }
        else if (!File.Exists(homeConfigPath))
        {
            drivingSummary = "config.cfg não encontrado — não será alterado";
            warnings.Add("config.cfg não foi encontrado na pasta do jogo; os ajustes de condução do preset não serão aplicados.");
        }
        else
        {
            try
            {
                string targetConfigRaw = TextFile.ReadText(homeConfigPath);
                ConfigOverlayResult configOverlay = ConfigFile.Overlay(targetConfigRaw, preset.DrivingSettings, "config.cfg", "\r\n");
                newConfigText = configOverlay.Text;
                drivingChanges = configOverlay.Changes.ToList();
                drivingWillBeWritten = configOverlay.HasFileChanges;
                drivingSummary = drivingWillBeWritten
                    ? $"{configOverlay.ChangedCount} alteradas, {configOverlay.AddedCount} adicionadas, {configOverlay.EqualCount} iguais"
                    : "Já está igual ao preset";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException)
            {
                drivingSummary = "config.cfg ilegível — não será alterado";
                warnings.Add($"Não foi possível ler o config.cfg da pasta do jogo; ajustes de condução não serão aplicados: {ex.Message}");
            }
        }

        var sourceHashes = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (controlsWillBeWritten)
        {
            sourceHashes[controlsPath] = TextFile.TryComputeSha256(controlsPath);
        }

        if (localWillBeWritten)
        {
            sourceHashes[localPath] = TextFile.TryComputeSha256(localPath);
        }

        if (drivingWillBeWritten)
        {
            sourceHashes[homeConfigPath] = TextFile.TryComputeSha256(homeConfigPath);
        }

        var files = new List<FileChangeSummary>
        {
            new("Perfil", "controls.sii", controlsWillBeWritten, controlsSummary),
        };

        if (preset.LocalSettings.Count > 0)
        {
            files.Add(new FileChangeSummary("Perfil", "config_local.cfg", localWillBeWritten, localSummary));
        }

        if (includeDrivingSettings && preset.DrivingSettings.Count > 0)
        {
            files.Add(new FileChangeSummary("Jogo (global)", "config.cfg", drivingWillBeWritten, drivingSummary));
        }

        return new ApplyPlan
        {
            Preset = preset,
            PresetControlsText = presetControlsText,
            Target = target,
            Strategy = strategy,
            StrategyLabel = strategyLabel,
            Remap = remap,
            NewControlsText = newControlsText,
            ResultingControlsVersion = resultingControlsVersion,
            NewConfigLocalText = newLocalText,
            NewConfigText = newConfigText,
            ControlsWillBeWritten = controlsWillBeWritten,
            ConfigLocalWillBeWritten = localWillBeWritten,
            ConfigCfgWillBeWritten = drivingWillBeWritten,
            IncludeDrivingSettings = includeDrivingSettings,
            LocalChanges = localChanges,
            DrivingChanges = drivingChanges,
            Files = files,
            Warnings = warnings,
            ControlsSummary = controlsSummary,
            ConfigLocalSummary = localSummary,
            ConfigCfgSummary = drivingSummary,
            SourceHashes = sourceHashes,
            GameRunningAtPreview = gameRunning,
            ChangedControlsCount = changedControlsCount,
            SkippedPresetKeys = skippedPresetKeys,
        };
    }

    private static int CountDifferentKeys(ControlsDocument target, ControlsDocument source)
    {
        var allKeys = new HashSet<string>(target.ByKey.Keys, StringComparer.Ordinal);
        foreach (string key in source.ByKey.Keys)
        {
            allKeys.Add(key);
        }

        int differences = 0;
        foreach (string key in allKeys)
        {
            bool targetHas = target.ByKey.TryGetValue(key, out ControlsLine? targetLine);
            bool sourceHas = source.ByKey.TryGetValue(key, out ControlsLine? sourceLine);
            if (targetHas != sourceHas
                || (targetHas && sourceHas && !string.Equals(targetLine!.Content, sourceLine!.Content, StringComparison.Ordinal)))
            {
                differences++;
            }
        }

        return differences;
    }

    private sealed record ControlsOverlayResult(
        string Text,
        int ChangedCount,
        int EqualCount,
        IReadOnlyList<string> SkippedKeys);

    /// <summary>
    /// Quando a versão do arquivo destino difere da do preset, substitui apenas chaves lógicas
    /// (tipo:nome) presentes em ambos; a estrutura, a versão e as chaves novas do destino são preservadas.
    /// </summary>
    private static ControlsOverlayResult BuildOverlay(ControlsDocument target, ControlsDocument source)
    {
        var replacements = new Dictionary<string, string>(StringComparer.Ordinal);
        var skipped = new List<string>();
        int changed = 0;
        int equal = 0;

        foreach (ControlsLine sourceLine in source.Lines)
        {
            if (target.ByKey.TryGetValue(sourceLine.LogicalKey, out ControlsLine? targetLine))
            {
                replacements[sourceLine.LogicalKey] = sourceLine.Content;
                if (string.Equals(targetLine.Content, sourceLine.Content, StringComparison.Ordinal))
                {
                    equal++;
                }
                else
                {
                    changed++;
                }
            }
            else
            {
                skipped.Add(sourceLine.LogicalKey);
            }
        }

        string text = target.RenderWithReplacements(replacements);
        ControlsDocument validated = ControlsParser.Parse(text);
        if (validated.Version != target.Version
            || validated.Lines.Count != target.Lines.Count
            || validated.DeclaredLineCount != target.DeclaredLineCount)
        {
            throw new InvalidOperationException("A sobreposição alterou a estrutura do arquivo destino.");
        }

        foreach (string targetOnlyKey in target.ByKey.Keys.Where(k => !source.ByKey.ContainsKey(k)))
        {
            ControlsLine expected = target.ByKey[targetOnlyKey];
            ControlsLine actual = validated.ByKey[targetOnlyKey];
            if (!string.Equals(expected.Content, actual.Content, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Chave exclusiva do destino foi alterada: {targetOnlyKey}");
            }
        }

        return new ControlsOverlayResult(text, changed, equal, skipped);
    }
}
