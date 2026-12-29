using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Ets2ControlKeeper.App.Presentation;
using Ets2ControlKeeper.Core.Config;
using Ets2ControlKeeper.Core.Models;

namespace Ets2ControlKeeper.App;

public partial class MainWindow
{
    private static string KindLabel(Ets2ProfileKind kind) => kind == Ets2ProfileKind.SteamCloud ? "Steam Cloud" : "Local";

    private Brush Res(string key) => (Brush)FindResource(key);

    private void UpdateUi()
    {
        ProfileRow? profile = SelectedProfile;
        PresetRow? preset = SelectedPreset;
        BackupRow? backup = SelectedBackup;

        UpdateInfoUi();
        UpdateErrorsBanner();
        if (MapperTab is not null)
        {
            MapperTab.SetGameRunning(_gameRunning);
        }

        ProfilesCountText.Text = _profiles.Count == 1 ? "1 perfil encontrado" : $"{_profiles.Count} perfis encontrados";
        ProfilesEmptyText.Visibility = _profiles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ProfilesEmptyText.Text = _homeDirectory is null
            ? "Pasta do ETS2 não encontrada.\nClique em \"Alterar pasta…\" e indique a pasta de dados do jogo (onde ficam config.cfg e as pastas profiles / steam_profiles)."
            : "Nenhum perfil encontrado nesta pasta.\nEntre no ETS2 ao menos uma vez ou confira a pasta em \"Alterar pasta…\".";

        PresetsCountText.Text = _presets.Count == 1 ? "1 preset salvo" : $"{_presets.Count} presets salvos";
        PresetsEmptyText.Visibility = _presets.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        BackupsCountText.Text = _backups.Count == 1
            ? "1 backup disponível — criado automaticamente antes de cada alteração"
            : $"{_backups.Count} backups disponíveis — criados automaticamente antes de cada alteração";
        BackupsEmptyText.Visibility = _backups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        UpdatePresetDetails(preset);
        UpdateBackupDetails(backup);
        UpdateActionHints(profile, preset, backup);
    }

    private void UpdateInfoUi()
    {
        if (_homeDirectory is null)
        {
            HomePathText.Text = "Não encontrada — clique em \"Alterar pasta…\"";
            HomePathText.Foreground = Res("WarningBrush");
            HomePathText.ToolTip = null;
        }
        else
        {
            HomePathText.Text = _homeDirectory;
            HomePathText.Foreground = Res("TextPrimaryBrush");
            HomePathText.ToolTip = _homeDirectory;
        }

        GameVersionText.Text = _homeDirectory is null ? "—" : _gameVersion;

        if (_deviceError is not null)
        {
            DevicesText.Text = $"DirectInput indisponível: {_deviceError}";
            DevicesText.Foreground = Res("WarningBrush");
            DevicesText.ToolTip = _deviceError;
        }
        else if (_devices.Count == 0)
        {
            DevicesText.Text = "Nenhum volante/controle detectado";
            DevicesText.Foreground = Res("TextMutedBrush");
            DevicesText.ToolTip = "Conecte o volante/pedais e clique em Atualizar. Ainda é possível aplicar o preset com os GUIDs originais.";
        }
        else
        {
            string names = string.Join(", ", _devices.Select(d => d.Name));
            DevicesText.Text = _devices.Count == 1 ? $"1 conectado: {names}" : $"{_devices.Count} conectados: {names}";
            DevicesText.Foreground = Res("TextPrimaryBrush");
            DevicesText.ToolTip = string.Join("\n", _devices.Select(d => $"• {d.Name} — {d.VidPidLabel}\n  {d.InstanceGuid}"));
        }

        if (_gameRunning)
        {
            GamePill.Background = Res("DangerSoftBrush");
            GamePillText.Foreground = Res("DangerBrush");
            GamePillText.Text = "Aberto";
            GamePill.ToolTip = "O Euro Truck Simulator 2 está aberto. Feche o jogo para alterar controles.";
        }
        else
        {
            GamePill.Background = Res("SuccessSoftBrush");
            GamePillText.Foreground = Res("SuccessBrush");
            GamePillText.Text = "Fechado";
            GamePill.ToolTip = "O jogo está fechado. Você pode salvar, aplicar e restaurar com segurança.";
        }
    }

    private void UpdateErrorsBanner()
    {
        var errors = new List<string>();
        if (!string.IsNullOrWhiteSpace(_loadError))
        {
            errors.Add(_loadError);
        }

        errors.AddRange(_settingsErrors);
        errors.AddRange(_profileErrors);
        errors.AddRange(_presetErrors.Select(e => "Preset: " + e));
        errors.AddRange(_backupErrors.Select(e => "Backup: " + e));

        if (errors.Count > 0)
        {
            BannerText.Text = string.Join("\n", errors.Distinct());
            BannerBorder.Visibility = Visibility.Visible;
        }
        else
        {
            BannerBorder.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateActionHints(ProfileRow? profile, PresetRow? preset, BackupRow? backup)
    {
        // Salvar preset
        SavePresetButton.IsEnabled = profile is not null
                                     && profile.Profile.HasControlsFile
                                     && profile.Profile.ControlsValid
                                     && !_gameRunning;
        if (_gameRunning)
        {
            SaveHintText.Text = "O jogo está aberto. Feche o Euro Truck Simulator 2 para salvar presets.";
        }
        else if (_homeDirectory is null)
        {
            SaveHintText.Text = "Indique a pasta do ETS2 para listar os perfis.";
        }
        else if (profile is null)
        {
            SaveHintText.Text = "Selecione um perfil de origem na lista.";
        }
        else if (!profile.Profile.HasControlsFile)
        {
            SaveHintText.Text = $"\"{profile.Name}\" ainda não tem controls.sii. Entre no perfil e abra Opções → Controles uma vez; depois volte e salve.";
        }
        else if (!profile.Profile.ControlsValid)
        {
            SaveHintText.Text = "O controls.sii deste perfil está inválido; não é possível salvá-lo como preset.";
        }
        else
        {
            SaveHintText.Text = $"Salva o controls.sii completo + câmbio/pedais/direção de \"{profile.Name}\".";
        }

        // Aplicar preset
        ApplyButton.IsEnabled = preset is not null && profile is not null && !_gameRunning;
        DeletePresetButton.IsEnabled = preset is not null && !_gameRunning;
        if (preset is null)
        {
            ApplyHintText.Text = "Selecione um preset salvo na lista de presets.";
        }
        else if (profile is null)
        {
            ApplyHintText.Text = "Selecione o perfil de destino na lista de perfis.";
        }
        else if (_gameRunning)
        {
            ApplyHintText.Text = "O jogo está aberto. Feche o Euro Truck Simulator 2 para aplicar.";
        }
        else if (!profile.Profile.HasControlsFile)
        {
            ApplyHintText.Text = $"O perfil \"{profile.Name}\" não tem controls.sii — o arquivo completo do preset será criado.";
        }
        else if (!profile.Profile.ControlsValid)
        {
            ApplyHintText.Text = "O controls.sii do perfil destino está inválido e será substituído (com backup e aviso).";
        }
        else if (profile.Profile.ControlsVersion != preset.Preset.ControlsVersion)
        {
            ApplyHintText.Text = $"Versões diferentes (destino v{profile.Profile.ControlsVersion}, preset v{preset.Preset.ControlsVersion}): será usada sobreposição por chave, preservando a estrutura do destino.";
        }
        else
        {
            ApplyHintText.Text = "Mesma versão do jogo: o controls.sii do preset substitui o do destino. A prévia mostra tudo antes de gravar.";
        }

        // Restaurar backup
        RestoreButton.IsEnabled = backup is not null && !_gameRunning;
        if (_gameRunning)
        {
            RestoreHintText.Text = "O jogo está aberto. Feche o Euro Truck Simulator 2 para restaurar backups.";
        }
        else if (backup is null)
        {
            RestoreHintText.Text = "Selecione um backup na lista.";
        }
        else
        {
            RestoreHintText.Text = "O estado atual dos arquivos é salvo em um novo backup de segurança antes de restaurar.";
        }
    }

    private void UpdatePresetDetails(PresetRow? row)
    {
        if (row is null)
        {
            PresetDetailsEmpty.Visibility = Visibility.Visible;
            PresetDetailsContent.Visibility = Visibility.Collapsed;
            return;
        }

        ControlPreset preset = row.Preset;
        PresetDetailsEmpty.Visibility = Visibility.Collapsed;
        PresetDetailsContent.Visibility = Visibility.Visible;

        DetailName.Text = preset.Name;
        string origin = string.IsNullOrWhiteSpace(preset.SourceProfileName) ? "origem desconhecida" : preset.SourceProfileName;
        DetailMeta.Text = $"Salvo em {Formatting.LocalDate(preset.CreatedAtUtc)} · origem: {origin}";

        DetailBadges.Children.Clear();
        AddBadge(DetailBadges, $"controls v{preset.ControlsVersion} · {preset.ControlsLineCount} linhas", "AccentBrush", "AccentSoftBrush");
        AddBadge(DetailBadges, $"Jogo {preset.GameVersion}", "TextSecondaryBrush", "SurfaceHoverBrush");
        if (preset.LocalSettings.Count > 0)
        {
            AddBadge(DetailBadges, $"{preset.LocalSettings.Count} chaves de câmbio/pedais", "InfoBrush", "InfoSoftBrush");
        }

        if (preset.DrivingSettings.Count > 0)
        {
            AddBadge(DetailBadges, $"{preset.DrivingSettings.Count} ajustes de condução", "SuccessBrush", "SuccessSoftBrush");
        }

        DetailDevices.ItemsSource = preset.Devices.Count == 0
            ? new[] { new DetailDeviceRow("—", "Nenhum dispositivo di8 salvo no preset", string.Empty) }
            : preset.Devices
                .Select(d => new DetailDeviceRow(
                    d.Slot,
                    string.IsNullOrWhiteSpace(d.DisplayName)
                        ? $"{d.Slot} ({DeviceIdFormatter.FormatVidPid(d.ProductGuid)})"
                        : d.DisplayName,
                    DeviceIdFormatter.FormatVidPid(d.ProductGuid)))
                .ToList();

        bool hasLocal = preset.LocalSettings.Count > 0;
        DetailLocalTitle.Visibility = hasLocal ? Visibility.Visible : Visibility.Collapsed;
        DetailLocalSettings.Visibility = hasLocal ? Visibility.Visible : Visibility.Collapsed;
        DetailLocalSettings.ItemsSource = hasLocal ? OrderSettings(preset.LocalSettings, ConfigKeys.LocalControlKeys) : null;

        bool hasDriving = preset.DrivingSettings.Count > 0;
        DetailDrivingSection.Visibility = hasDriving ? Visibility.Visible : Visibility.Collapsed;
        DetailDrivingSettings.ItemsSource = hasDriving ? OrderSettings(preset.DrivingSettings, ConfigKeys.DrivingAidKeys) : null;
    }

    private void UpdateBackupDetails(BackupRow? row)
    {
        if (row is null)
        {
            BackupDetailsEmpty.Visibility = Visibility.Visible;
            BackupDetailsContent.Visibility = Visibility.Collapsed;
            return;
        }

        BackupManifest manifest = row.Manifest;
        BackupDetailsEmpty.Visibility = Visibility.Collapsed;
        BackupDetailsContent.Visibility = Visibility.Visible;

        BackupDetailTitle.Text = manifest.Reason;
        string preset = string.IsNullOrWhiteSpace(manifest.PresetName) ? string.Empty : $" Preset: \"{manifest.PresetName}\".";
        string strategy = string.IsNullOrWhiteSpace(manifest.StrategyDescription) ? string.Empty : $" Estratégia: {manifest.StrategyDescription}.";
        BackupDetailMeta.Text = $"Criado em {Formatting.LocalDate(manifest.CreatedAtUtc)} · perfil \"{manifest.TargetProfileName}\" ({KindLabel(manifest.TargetProfileKind)}).{preset}{strategy}";

        BackupFilesItems.ItemsSource = manifest.Files.Select(f =>
        {
            bool existed = f.ExistedBefore;
            return new BackupFileRow(
                f.FileName,
                f.Scope == BackupScope.Home ? "Jogo (global)" : "Perfil",
                existed ? $"Restaurar · {Formatting.FileSize(f.OriginalLength ?? 0)}" : "Remover · não existia",
                existed ? Palette.Success : Palette.Warning,
                existed ? Palette.SuccessSoft : Palette.WarningSoft);
        }).ToList();
    }

    private static List<KeyValueRow> OrderSettings(IReadOnlyDictionary<string, string> settings, IReadOnlyList<string> canonicalOrder)
    {
        var rows = new List<KeyValueRow>();
        foreach (string key in canonicalOrder)
        {
            if (settings.TryGetValue(key, out string? value))
            {
                rows.Add(new KeyValueRow(key, ConfigKeys.GetLabel(key), ConfigKeys.FormatDisplayValue(key, value)));
            }
        }

        foreach (KeyValuePair<string, string> pair in settings)
        {
            if (!canonicalOrder.Contains(pair.Key))
            {
                rows.Add(new KeyValueRow(pair.Key, ConfigKeys.GetLabel(pair.Key), ConfigKeys.FormatDisplayValue(pair.Key, pair.Value)));
            }
        }

        return rows;
    }

    private void AddBadge(WrapPanel panel, string text, string foregroundKey, string backgroundKey)
    {
        panel.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 3, 8, 4),
            Margin = new Thickness(0, 0, 6, 6),
            Background = (Brush)FindResource(backgroundKey),
            Child = new TextBlock
            {
                Text = text,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource(foregroundKey),
            },
        });
    }
}
