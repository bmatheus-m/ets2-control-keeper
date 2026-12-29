using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Ets2ControlKeeper.App.Presentation;
using Ets2ControlKeeper.App.Services;
using Ets2ControlKeeper.App.Views;
using Ets2ControlKeeper.Core.Backups;
using Ets2ControlKeeper.Core.Game;
using Ets2ControlKeeper.Core.Models;
using Ets2ControlKeeper.Core.Presets;
using Ets2ControlKeeper.Core.Services;

namespace Ets2ControlKeeper.App;

public partial class MainWindow : Window
{
    private readonly AppPaths _paths = AppPaths.Default;
    private readonly SettingsStore _settingsStore;
    private readonly PresetStore _presetStore;
    private readonly BackupStore _backupStore;
    private readonly PresetService _presetService;
    private readonly ApplyService _applyService;
    private readonly ApplyPlanner _planner = new();
    private readonly Ets2ProcessProbe _probe = new();
    private readonly DirectInputDeviceProvider _deviceProvider = new();
    private readonly DispatcherTimer _gameTimer;
    private readonly ObservableCollection<ProfileRow> _profiles = new();
    private readonly ObservableCollection<PresetRow> _presets = new();
    private readonly ObservableCollection<BackupRow> _backups = new();
    private AppSettings _settings;
    private string? _homeDirectory;
    private string _gameVersion = "—";
    private IReadOnlyList<InputDeviceInfo> _devices = Array.Empty<InputDeviceInfo>();
    private string? _deviceError;
    private bool _gameRunning;
    private bool _suppressSelection;
    private string? _loadError;
    private List<string> _profileErrors = new();
    private List<string> _presetErrors = new();
    private List<string> _backupErrors = new();
    private List<string> _settingsErrors = new();

    public MainWindow()
    {
        InitializeComponent();

        // Mantém a janela dentro da área útil em telas menores que 1366x768.
        Width = Math.Min(Width, Math.Max(MinWidth, SystemParameters.WorkArea.Width - 24));
        Height = Math.Min(Height, Math.Max(MinHeight, SystemParameters.WorkArea.Height - 24));

        _settingsStore = new SettingsStore(_paths.SettingsPath);
        _presetStore = new PresetStore(_paths.PresetsDirectory);
        _backupStore = new BackupStore(_paths.BackupsDirectory);
        _presetService = new PresetService(_presetStore, _probe);
        _applyService = new ApplyService(_backupStore, _probe);

        ProfilesList.ItemsSource = _profiles;
        PresetsList.ItemsSource = _presets;
        BackupsList.ItemsSource = _backups;

        MapperTab.Initialize(_presetService, _backupStore, _probe, _deviceProvider);
        MapperTab.DataChanged += MapperTab_DataChanged;
        Closed += (_, _) => MapperTab.Shutdown();

        _settings = _settingsStore.Load();
        _settingsErrors = _settingsStore.LastErrors.ToList();

        ReloadAll();

        _gameTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _gameTimer.Tick += GameTimer_Tick;
        _gameTimer.Start();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowTheme.ApplyDarkTitleBar(this);
    }

    private ProfileRow? SelectedProfile => ProfilesList.SelectedItem as ProfileRow;

    private PresetRow? SelectedPreset => PresetsList.SelectedItem as PresetRow;

    private BackupRow? SelectedBackup => BackupsList.SelectedItem as BackupRow;

    private bool IsGameRunningNow()
    {
        try
        {
            return _probe.IsRunning();
        }
        catch
        {
            return false;
        }
    }

    private void ReloadAll(string? selectPresetId = null, string? selectProfileKey = null, string? selectBackupId = null)
    {
        string? desiredProfileKey = selectProfileKey ?? SelectedProfile?.Key;
        string? desiredPresetId = selectPresetId ?? SelectedPreset?.Preset.Id;
        string? desiredBackupId = selectBackupId ?? SelectedBackup?.Manifest.Id;

        _loadError = null;
        _gameRunning = IsGameRunningNow();

        DeviceScanResult deviceScan = _deviceProvider.Scan();
        _devices = deviceScan.Devices;
        _deviceError = deviceScan.Error;

        ResolveHome();

        var profileErrors = new List<string>();
        var profileRows = new List<ProfileRow>();
        if (_homeDirectory is not null)
        {
            try
            {
                ProfileScanResult scan = Ets2ProfileScanner.Scan(_homeDirectory);
                profileRows.AddRange(scan.Profiles.Select(p => new ProfileRow(p)));
                profileErrors.AddRange(scan.Errors);
                _gameVersion = GameVersionReader.Read(_homeDirectory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                profileErrors.Add($"Não foi possível ler os perfis: {ex.Message}");
                _gameVersion = "—";
            }
        }
        else
        {
            _gameVersion = "—";
        }

        _profileErrors = profileErrors;

        var presetRows = new List<PresetRow>();
        try
        {
            presetRows.AddRange(_presetStore.List().Select(p => new PresetRow(p)));
            _presetErrors = _presetStore.LastErrors.ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _presetErrors = new List<string> { $"Não foi possível listar os presets: {ex.Message}" };
        }

        var backupRows = new List<BackupRow>();
        try
        {
            backupRows.AddRange(_backupStore.List().Select(b => new BackupRow(b)));
            _backupErrors = _backupStore.LastErrors.ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _backupErrors = new List<string> { $"Não foi possível listar os backups: {ex.Message}" };
        }

        _suppressSelection = true;
        try
        {
            _profiles.Clear();
            foreach (ProfileRow row in profileRows)
            {
                _profiles.Add(row);
            }

            ProfilesList.SelectedItem = _profiles.FirstOrDefault(r => r.Key == desiredProfileKey) ?? _profiles.FirstOrDefault();

            _presets.Clear();
            foreach (PresetRow row in presetRows)
            {
                _presets.Add(row);
            }

            PresetsList.SelectedItem = _presets.FirstOrDefault(r => r.Preset.Id == desiredPresetId) ?? _presets.FirstOrDefault();

            _backups.Clear();
            foreach (BackupRow row in backupRows)
            {
                _backups.Add(row);
            }

            BackupsList.SelectedItem = _backups.FirstOrDefault(r => r.Manifest.Id == desiredBackupId) ?? _backups.FirstOrDefault();
        }
        finally
        {
            _suppressSelection = false;
        }

        UpdateUi();

        MapperTab.SetEnvironment(
            profileRows.Select(r => r.Profile).ToList(),
            presetRows.Select(r => r.Preset).ToList(),
            _devices,
            _deviceError,
            _gameRunning,
            _homeDirectory,
            _gameVersion);
    }

    private void MapperTab_DataChanged(string? profileKey, string? backupId, string? presetId)
    {
        ReloadAll(selectPresetId: presetId, selectProfileKey: profileKey, selectBackupId: backupId);
    }

    private void ResolveHome()
    {
        string? saved = _settings.HomeDirectory;
        if (!string.IsNullOrWhiteSpace(saved) && Ets2HomeLocator.LooksLikeEts2Home(saved))
        {
            _homeDirectory = Path.GetFullPath(saved);
            return;
        }

        _homeDirectory = Ets2HomeLocator.FindDefault();
    }

    private void GameTimer_Tick(object? sender, EventArgs e)
    {
        if (!IsVisible)
        {
            return;
        }

        bool running = IsGameRunningNow();
        if (running == _gameRunning)
        {
            return;
        }

        _gameRunning = running;
        if (!running)
        {
            // Ao fechar o jogo os arquivos podem ter mudado (controles, versão); recarrega tudo.
            ReloadAll();
        }
        else
        {
            UpdateUi();
        }
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (ControlsTab is null || BackupsTab is null || MapperTab is null || NavMapper is null)
        {
            return;
        }

        bool controls = NavControls.IsChecked == true;
        bool mapper = NavMapper.IsChecked == true;
        ControlsTab.Visibility = controls ? Visibility.Visible : Visibility.Collapsed;
        MapperTab.Visibility = mapper ? Visibility.Visible : Visibility.Collapsed;
        BackupsTab.Visibility = !controls && !mapper ? Visibility.Visible : Visibility.Collapsed;

        if (!mapper)
        {
            MapperTab.StopCapture();
        }
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        ReloadAll();
    }

    private void ChangeFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Selecione a pasta de dados do Euro Truck Simulator 2",
            Multiselect = false,
        };

        if (!string.IsNullOrWhiteSpace(_homeDirectory) && Directory.Exists(_homeDirectory))
        {
            dialog.InitialDirectory = _homeDirectory;
        }

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        string chosen = dialog.FolderName;
        if (!Ets2HomeLocator.LooksLikeEts2Home(chosen))
        {
            MessageDialog.Error(
                this,
                "Pasta inválida",
                "A pasta selecionada não parece ser a pasta de dados do Euro Truck Simulator 2.",
                "Ela deve conter config.cfg e/ou as subpastas profiles ou steam_profiles.\n\nExemplo: C:\\Users\\Você\\Documents\\Euro Truck Simulator 2");
            return;
        }

        _settings.HomeDirectory = Path.GetFullPath(chosen);
        try
        {
            _settingsStore.Save(_settings);
            _settingsErrors = new List<string>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageDialog.Error(this, "Não foi possível salvar a configuração", ex.Message);
        }

        ReloadAll(selectProfileKey: string.Empty, selectPresetId: null, selectBackupId: null);
    }

    private void ProfilesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_suppressSelection)
        {
            UpdateUi();
        }
    }

    private void PresetsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_suppressSelection)
        {
            UpdateUi();
        }
    }

    private void BackupsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_suppressSelection)
        {
            UpdateUi();
        }
    }

    private void SavePreset_Click(object sender, RoutedEventArgs e)
    {
        ProfileRow? row = SelectedProfile;
        if (row is null)
        {
            return;
        }

        _gameRunning = IsGameRunningNow();
        if (_gameRunning)
        {
            UpdateUi();
            ShowGameRunning();
            return;
        }

        bool hasGlobalConfig = _homeDirectory is not null && File.Exists(Path.Combine(_homeDirectory, "config.cfg"));
        var dialog = new SavePresetWindow(row.Profile, hasGlobalConfig) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        DeviceScanResult deviceScan = _deviceProvider.Scan();
        _devices = deviceScan.Devices;
        _deviceError = deviceScan.Error;

        try
        {
            SavePresetResult result = _presetService.SaveFromProfile(row.Profile, dialog.PresetName, dialog.IncludeDrivingSettings, _devices);
            ControlPreset preset = result.Preset;
            ReloadAll(selectPresetId: preset.Id, selectProfileKey: row.Key);

            string message = $"Preset \"{preset.Name}\" salvo: controls.sii v{preset.ControlsVersion} ({preset.ControlsLineCount} linhas), " +
                             $"{preset.LocalSettings.Count} chaves de câmbio/pedais/direção" +
                             (preset.DrivingSettings.Count > 0 ? $" e {preset.DrivingSettings.Count} ajustes de condução." : ".");
            if (result.Warnings.Count > 0)
            {
                MessageDialog.Info(this, "Preset salvo com avisos", message, "Avisos:\n- " + string.Join("\n- ", result.Warnings));
            }
            else
            {
                MessageDialog.Info(
                    this,
                    "Preset salvo",
                    message,
                    "Agora selecione o perfil de destino na lista de perfis e clique em \"Aplicar no perfil selecionado\".");
            }
        }
        catch (GameRunningException)
        {
            ReloadAll();
            ShowGameRunning();
        }
        catch (Exception ex) when (ex is PresetValidationException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            MessageDialog.Error(this, "Não foi possível salvar o preset", ex.Message);
            ReloadAll();
        }
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        PresetRow? presetRow = SelectedPreset;
        ProfileRow? profileRow = SelectedProfile;
        if (presetRow is null || profileRow is null)
        {
            return;
        }

        DeviceScanResult deviceScan = _deviceProvider.Scan();
        _devices = deviceScan.Devices;
        _deviceError = deviceScan.Error;
        _gameRunning = IsGameRunningNow();
        if (_gameRunning)
        {
            UpdateUi();
            ShowGameRunning();
            return;
        }

        ControlPreset preset = presetRow.Preset;
        Ets2Profile target = profileRow.Profile;

        string controlsText;
        try
        {
            controlsText = _presetStore.LoadControlsText(preset.Id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or FileNotFoundException)
        {
            MessageDialog.Error(this, "Não foi possível ler o preset", ex.Message);
            ReloadAll();
            return;
        }

        ApplyPlan BuildPlan(bool includeDriving) =>
            _planner.BuildPlan(preset, controlsText, target, _devices, includeDriving, IsGameRunningNow(), _deviceError);

        ApplyPlan initialPlan;
        try
        {
            initialPlan = BuildPlan(preset.DrivingSettings.Count > 0);
        }
        catch (Exception ex) when (ex is PresetValidationException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            MessageDialog.Error(this, "Não foi possível preparar a prévia", ex.Message);
            ReloadAll();
            return;
        }

        var preview = new PreviewWindow(initialPlan, BuildPlan, plan => _applyService.Apply(plan)) { Owner = this };
        bool? applied = preview.ShowDialog();

        if (preview.Failure is not null)
        {
            ShowApplyFailure(preview.Failure);
            ReloadAll();
            return;
        }

        if (applied == true && preview.Result is { } result)
        {
            ReloadAll(selectPresetId: preset.Id, selectProfileKey: profileRow.Key, selectBackupId: result.Backup?.Id);
            ShowApplySuccess(result);
        }
        else
        {
            _gameRunning = IsGameRunningNow();
            UpdateUi();
        }
    }

    private void DeletePreset_Click(object sender, RoutedEventArgs e)
    {
        PresetRow? row = SelectedPreset;
        if (row is null)
        {
            return;
        }

        _gameRunning = IsGameRunningNow();
        if (_gameRunning)
        {
            UpdateUi();
            ShowGameRunning();
            return;
        }

        bool confirm = MessageDialog.Confirm(
            this,
            "Excluir preset",
            $"Excluir o preset \"{row.Name}\"?",
            "O controls.sii guardado neste preset será apagado. Perfis do ETS2, arquivos do jogo e backups não são afetados.",
            "Excluir",
            danger: true);
        if (!confirm)
        {
            return;
        }

        try
        {
            _presetStore.Delete(row.Preset.Id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            MessageDialog.Error(this, "Não foi possível excluir o preset", ex.Message);
        }

        ReloadAll(selectPresetId: string.Empty);
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        BackupRow? row = SelectedBackup;
        if (row is null)
        {
            return;
        }

        _gameRunning = IsGameRunningNow();
        if (_gameRunning)
        {
            UpdateUi();
            ShowGameRunning();
            return;
        }

        BackupManifest manifest = row.Manifest;
        var lines = new List<string>
        {
            $"Perfil: {manifest.TargetProfileName} ({KindLabel(manifest.TargetProfileKind)})",
            $"Estado de: {Formatting.LocalDate(manifest.CreatedAtUtc)} — {manifest.Reason}",
            string.Empty,
        };
        foreach (BackupFileEntry file in manifest.Files)
        {
            lines.Add(file.ExistedBefore
                ? $"• {file.FileName}: será restaurado ({Formatting.FileSize(file.OriginalLength ?? 0)})"
                : $"• {file.FileName}: não existia antes — será removido");
        }

        lines.Add(string.Empty);
        lines.Add("Antes de restaurar, o estado atual é salvo em um novo backup de segurança.");

        bool confirm = MessageDialog.Confirm(
            this,
            "Restaurar backup",
            $"Voltar o perfil \"{manifest.TargetProfileName}\" ao estado de {Formatting.LocalDate(manifest.CreatedAtUtc)}?",
            string.Join("\n", lines),
            "Restaurar");
        if (!confirm)
        {
            return;
        }

        try
        {
            RestoreResult result = _applyService.RestoreBackup(manifest);
            ReloadAll(selectBackupId: result.SafetyBackup?.Id);

            string details = "Arquivos restaurados:\n  • " + string.Join("\n  • ", result.RestoredFiles);
            if (result.SafetyBackup is not null)
            {
                details += $"\n\nBackup de segurança do estado anterior: {result.SafetyBackup.Id}";
            }

            MessageDialog.Info(
                this,
                "Backup restaurado",
                $"O perfil \"{manifest.TargetProfileName}\" voltou ao estado de {Formatting.LocalDate(manifest.CreatedAtUtc)}.",
                details);
        }
        catch (GameRunningException)
        {
            ReloadAll();
            ShowGameRunning();
        }
        catch (Exception ex) when (ex is ApplyConflictException or ApplyFailedException or InvalidDataException or IOException or UnauthorizedAccessException or FileNotFoundException)
        {
            MessageDialog.Error(this, "Não foi possível restaurar o backup", ex.Message, ex.InnerException?.Message);
            ReloadAll();
        }
    }

    private void ShowGameRunning()
    {
        MessageDialog.Error(
            this,
            "O jogo está aberto",
            "Feche o Euro Truck Simulator 2 antes de salvar, aplicar ou restaurar controles.",
            "O jogo mantém os arquivos de configuração em uso e pode sobrescrever alterações feitas enquanto está em execução.");
    }

    private void ShowApplyFailure(Exception ex)
    {
        switch (ex)
        {
            case GameRunningException:
                ShowGameRunning();
                break;
            case ApplyConflictException:
                MessageDialog.Error(this, "Prévia desatualizada", ex.Message);
                break;
            case ApplyFailedException:
                MessageDialog.Error(this, "Falha ao aplicar o preset", ex.Message, ex.InnerException?.Message);
                break;
            default:
                MessageDialog.Error(this, "Falha ao aplicar o preset", ex.Message);
                break;
        }
    }

    private void ShowApplySuccess(ApplyResult result)
    {
        ApplyPlan plan = result.Plan;
        var details = new List<string>();
        if (result.WrittenFiles.Count > 0)
        {
            details.Add("Arquivos gravados:");
            details.AddRange(result.WrittenFiles.Select(f => $"  • {f}"));
        }

        if (result.Backup is not null)
        {
            details.Add(string.Empty);
            details.Add("Backup criado antes de gravar:");
            details.AddRange(result.Backup.Files.Select(f => f.ExistedBefore
                ? $"  • {f.FileName} (cópia guardada)"
                : $"  • {f.FileName} (não existia — será removido ao restaurar)"));
            details.Add($"ID: {result.Backup.Id}");
            details.Add("Restaure na aba Backups se precisar voltar atrás.");
        }

        details.Add(string.Empty);
        details.Add("Abra o ETS2 e confira Opções → Controles. O perfil já deve estar com volante, pedais e câmbio configurados.");

        MessageDialog.Info(
            this,
            "Preset aplicado",
            $"\"{plan.Preset.Name}\" aplicado no perfil \"{plan.Target.Name}\".",
            string.Join("\n", details));
    }
}
