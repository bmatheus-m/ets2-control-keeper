using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Ets2ControlKeeper.App.Presentation;
using Ets2ControlKeeper.App.Services;
using Ets2ControlKeeper.Core.Backups;
using Ets2ControlKeeper.Core.Game;
using Ets2ControlKeeper.Core.Mapping;
using Ets2ControlKeeper.Core.Models;
using Ets2ControlKeeper.Core.Services;
using Ets2ControlKeeper.Core.Sii;

namespace Ets2ControlKeeper.App.Views;

/// <summary>
/// Mapeador interativo: lista as ações e eixos editáveis do controls.sii do perfil selecionado,
/// captura botões/POV e eixos analógicos via DirectInput e aplica as alterações com prévia e backup.
/// </summary>
public partial class MapperView : UserControl
{
    private const string InvalidStaleMarker = "\u0000inválido";

    /// <summary>Tag do chip "Principais" (não colide com nomes de categoria).</summary>
    private const string FeaturedFilter = "\u0001principais";

    private readonly ControlsEditPlanner _planner = new();
    private readonly ObservableCollection<ProfileRow> _profileRows = new();
    private readonly Dictionary<string, PendingEdit> _pending = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _effectiveExpressions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _effectiveInputs = new(StringComparer.Ordinal);

    private PresetService? _presetService;
    private IGameProcessProbe? _probe;
    private DirectInputDeviceProvider? _deviceProvider;
    private ControlsEditService? _editService;
    private DispatcherTimer? _captureTimer;
    private DirectInputCaptureSession? _captureSession;

    private IReadOnlyList<Ets2Profile> _profiles = Array.Empty<Ets2Profile>();
    private IReadOnlyList<ControlPreset> _presets = Array.Empty<ControlPreset>();
    private IReadOnlyList<InputDeviceInfo> _devices = Array.Empty<InputDeviceInfo>();
    private string? _deviceError;
    private bool _gameRunning;
    private string? _homeDirectory;
    private string _gameVersion = "—";

    private ProfileControlsLoad? _load;
    private ControlsDocument? _rowsDocument;
    private List<MappingActionBinding> _bindings = new();
    private List<MappingAxisBinding> _axisBindings = new();
    private List<MapperActionRow> _rows = new();
    private MapperActionRow? _selectedRow;
    private string? _selectedKey;
    private string? _selectedActionName;
    private string _selectedCategory = FeaturedFilter;
    private string? _staleHash;
    private bool _staleInvalid;
    private string? _captureMessage;
    private string? _captureFeedback;
    private int _unmappedCount;
    private int _featuredTotal;
    private int _featuredMapped;

    private bool _suppressProfileSelection;
    private bool _suppressActionSelection;
    private bool _suppressCategoryCheck;

    public MapperView()
    {
        InitializeComponent();
        ProfilesList.ItemsSource = _profileRows;
        _captureTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
        _captureTimer.Tick += CaptureTimer_Tick;
    }

    /// <summary>Disparado depois de gravar o controls.sii, salvar/atualizar preset ou quando a tela precisa recarregar o ambiente.</summary>
    public event Action<string?, string?, string?>? DataChanged;

    public void Initialize(
        PresetService presetService,
        BackupStore backupStore,
        IGameProcessProbe probe,
        DirectInputDeviceProvider deviceProvider)
    {
        _presetService = presetService;
        _probe = probe;
        _deviceProvider = deviceProvider;
        _editService = new ControlsEditService(backupStore, probe);
    }

    public void SetEnvironment(
        IReadOnlyList<Ets2Profile> profiles,
        IReadOnlyList<ControlPreset> presets,
        IReadOnlyList<InputDeviceInfo> devices,
        string? deviceError,
        bool gameRunning,
        string? homeDirectory,
        string gameVersion)
    {
        _profiles = profiles ?? Array.Empty<Ets2Profile>();
        _presets = presets ?? Array.Empty<ControlPreset>();
        _devices = devices ?? Array.Empty<InputDeviceInfo>();
        _deviceError = deviceError;
        _gameRunning = gameRunning;
        _homeDirectory = homeDirectory;
        _gameVersion = string.IsNullOrWhiteSpace(gameVersion) ? "—" : gameVersion;

        _suppressProfileSelection = true;
        try
        {
            _profileRows.Clear();
            foreach (Ets2Profile profile in _profiles)
            {
                _profileRows.Add(new ProfileRow(profile));
            }

            ProfileRow? match = _profileRows.FirstOrDefault(r => string.Equals(r.Key, _selectedKey, StringComparison.Ordinal));
            if (match is null)
            {
                match = _profileRows.FirstOrDefault(r =>
                            r.Profile.ControlsValid && string.Equals(r.Name, "Draghoul", StringComparison.OrdinalIgnoreCase))
                        ?? _profileRows.FirstOrDefault(r => r.Profile.ControlsValid)
                        ?? _profileRows.FirstOrDefault();
                bool changed = !string.Equals(match?.Key, _selectedKey, StringComparison.Ordinal);
                _selectedKey = match?.Key;
                if (changed)
                {
                    ResetEditingState();
                }
            }

            ProfilesList.SelectedItem = match;
        }
        finally
        {
            _suppressProfileSelection = false;
        }

        ReloadSelectedProfile(discardPending: false);
    }

    public void SetGameRunning(bool running)
    {
        if (_gameRunning == running)
        {
            return;
        }

        _gameRunning = running;
        RenderAll();
    }

    /// <summary>Encerra a captura e libera o DirectInput (troca de aba, fechamento da janela).</summary>
    public void StopCapture()
    {
        StopCaptureCore();
        if (IsLoaded)
        {
            UpdateCaptureUi();
        }
    }

    public void Shutdown()
    {
        StopCaptureCore();
    }

    private sealed record PendingEdit(string ActionName, bool IsAxis, PhysicalToken? Token);

    private bool IsCapturing => _captureSession is not null;

    private static string KeyOf(Ets2Profile profile) =>
        $"{(profile.Kind == Ets2ProfileKind.SteamCloud ? "steam" : "local")}:{profile.Id}";

    private static bool SameHash(string? a, string? b) =>
        !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static bool SameFolder(Ets2Profile a, Ets2Profile b)
    {
        try
        {
            return string.Equals(Path.GetFullPath(a.DirectoryPath), Path.GetFullPath(b.DirectoryPath), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private void ResetEditingState()
    {
        StopCaptureCore();
        _pending.Clear();
        _effectiveInputs.Clear();
        _staleHash = null;
        _staleInvalid = false;
        _selectedActionName = null;
        _selectedRow = null;
        _captureMessage = null;
        _captureFeedback = null;
        _selectedCategory = FeaturedFilter;
    }

    private void ReloadSelectedProfile(bool discardPending)
    {
        if (ProfilesList.SelectedItem is not ProfileRow row)
        {
            _pending.Clear();
            _staleHash = null;
            _staleInvalid = false;
            SetLoad(null);
            return;
        }

        ProfileControlsLoad fresh = _planner.LoadProfile(row.Profile);

        // Arquivo idêntico ao carregado: mantém o documento, as linhas e as pendências.
        if (_load is { IsValid: true } && fresh.IsValid && SameHash(fresh.Sha256, _load.Sha256) && SameFolder(fresh.Profile, _load.Profile))
        {
            _load = fresh with { Document = _load.Document };
            _staleHash = null;
            _staleInvalid = false;
            RenderAll();
            return;
        }

        // Com alterações pendentes, o documento antigo é mantido para não perder o trabalho;
        // o banner pede para recarregar quando o arquivo mudou.
        if (!discardPending && _pending.Count > 0 && _load is { IsValid: true })
        {
            _staleHash = fresh.IsValid ? fresh.Sha256 : InvalidStaleMarker;
            _staleInvalid = !fresh.IsValid;
            RenderAll();
            return;
        }

        _pending.Clear();
        _staleHash = null;
        _staleInvalid = false;
        SetLoad(fresh);
    }

    private void SetLoad(ProfileControlsLoad? load)
    {
        bool reuseRows = load is { IsValid: true }
                         && _load is { IsValid: true }
                         && _rowsDocument is not null
                         && SameHash(_load.Sha256, load.Sha256)
                         && SameFolder(_load.Profile, load.Profile);
        _load = load;

        if (_load is not { IsValid: true } || _load.Document is null)
        {
            StopCaptureCore();
            _pending.Clear();
            _staleHash = null;
            _staleInvalid = false;
            _rowsDocument = null;
            _bindings = new List<MappingActionBinding>();
            _axisBindings = new List<MappingAxisBinding>();
            _rows = new List<MapperActionRow>();
            _selectedRow = null;
            _selectedActionName = null;
            _effectiveExpressions.Clear();
            _effectiveInputs.Clear();
            _selectedCategory = FeaturedFilter;
            RebuildCategoryChips();
            ApplyFilter();
            RenderAll();
            return;
        }

        if (reuseRows)
        {
            RefreshEffectiveExpressions();
            RefreshAllRows();
        }
        else
        {
            _rowsDocument = _load.Document;
            _bindings = MappingCatalog.Resolve(_load.Document).Where(b => b.Analysis.IsEditable).ToList();
            _axisBindings = MappingAxisCatalog.Resolve(_load.Document).ToList();
            _rows = _axisBindings.Select(MapperActionRow.FromAxis)
                .Concat(_bindings.Select(MapperActionRow.FromAction))
                .ToList();
            if (_selectedCategory.Length > 0 && !HasRowsInCategory(_selectedCategory))
            {
                _selectedCategory = string.Empty;
            }

            RebuildCategoryChips();
            RefreshEffectiveExpressions();
            RefreshAllRows();
            ApplyFilter();
        }

        RenderAll();
    }

    private bool HasRowsInCategory(string category) =>
        category == FeaturedFilter
            ? _rows.Any(r => r.IsFeatured)
            : _rows.Any(r => string.Equals(r.Category, category, StringComparison.Ordinal));

    private string OriginalExpression(string actionName) =>
        _load?.Document?.Find("mix", actionName)?.Expression ?? string.Empty;

    private string OriginalInputExpression(string inputName) =>
        _load?.Document?.Find("input", inputName)?.Expression ?? string.Empty;

    private string EffectiveFor(string actionName) =>
        _effectiveExpressions.TryGetValue(actionName, out string? effective) ? effective : OriginalExpression(actionName);

    private string EffectiveInputFor(string inputName) =>
        _effectiveInputs.TryGetValue(inputName, out string? effective) ? effective : OriginalInputExpression(inputName);

    private void RefreshEffectiveExpressions()
    {
        _effectiveExpressions.Clear();
        _effectiveInputs.Clear();
        if (_load is not { IsValid: true } || _load.Document is null)
        {
            return;
        }

        foreach (PendingEdit edit in _pending.Values)
        {
            if (edit.IsAxis)
            {
                ControlsLine? inputLine = _load.Document.Find("input", edit.ActionName);
                if (inputLine is null)
                {
                    continue;
                }

                try
                {
                    _effectiveInputs[edit.ActionName] = AxisBinding.SetToken(inputLine.Expression, edit.Token);
                }
                catch (MappingValidationException)
                {
                    // Só edições válidas entram em _pending; por segurança a linha volta ao original.
                }

                continue;
            }

            ControlsLine? line = _load.Document.Find("mix", edit.ActionName);
            if (line is null)
            {
                continue;
            }

            try
            {
                _effectiveExpressions[edit.ActionName] = BindingExpression.SetPhysicalToken(line.Expression, edit.Token);
            }
            catch (MappingValidationException)
            {
                // Só edições válidas entram em _pending; por segurança a linha volta ao original.
            }
        }
    }

    private void RefreshAfterPendingChange()
    {
        if (_pending.Count == 0 && _staleHash is not null)
        {
            ReloadSelectedProfile(discardPending: true);
            return;
        }

        RefreshEffectiveExpressions();
        RefreshAllRows();
        RenderHeaderCounts();
        RenderPending();
        RenderDetail();
        UpdateApplyUi();
    }

    private static string DescribeBinding(BindingExpressionInfo info)
    {
        if (info.BindableTokens.Count > 0)
        {
            return string.Join(" + ", info.BindableTokens.Select(t => t.DisplayWithSlot));
        }

        if (info.PhysicalTokens.Count > 0)
        {
            return "Sem botão — usa eixo analógico";
        }

        return info.Terms.Any(t => !t.IsPhysical) ? "Sem botão — usa teclado/mouse" : "Sem botão físico";
    }

    private void RefreshAllRows()
    {
        _unmappedCount = 0;
        _featuredTotal = 0;
        _featuredMapped = 0;
        foreach (MapperActionRow row in _rows)
        {
            if (row.IsAxis)
            {
                RefreshAxisRow(row);
            }
            else
            {
                RefreshActionRow(row);
            }
        }
    }

    private void RefreshActionRow(MapperActionRow row)
    {
        string original = OriginalExpression(row.ActionName);
        string effective = EffectiveFor(row.ActionName);
        BindingExpressionInfo info = BindingExpression.Analyze(effective);
        bool hasPending = _pending.TryGetValue(row.ActionName, out PendingEdit? pending);
        bool mapped = info.BindableTokens.Count > 0;
        if (!mapped)
        {
            _unmappedCount++;
        }

        if (row.IsFeatured)
        {
            _featuredTotal++;
            if (mapped)
            {
                _featuredMapped++;
            }
        }

        string bindingLine;
        Brush bindingForeground;
        string badgeText;
        Brush badgeForeground = Brushes.Transparent;
        Brush badgeBackground = Brushes.Transparent;
        string tooltip;

        if (hasPending && pending is not null)
        {
            bindingLine = pending.Token is null ? DescribeBinding(info) : pending.Token.DisplayWithSlot;
            bindingForeground = Palette.Accent;
            badgeText = pending.Token is null ? "Limpar" : "Pendente";
            badgeForeground = Palette.Accent;
            badgeBackground = Palette.AccentSoft;
            tooltip = $"Alteração pendente (ainda não gravada).\nNo arquivo: {original}\nDepois de aplicar: {effective}";
        }
        else
        {
            bindingLine = DescribeBinding(info);
            if (info.BindableTokens.Count == 0)
            {
                bindingForeground = Palette.TextMuted;
                badgeText = "Sem botão";
                badgeForeground = Palette.Warning;
                badgeBackground = Palette.WarningSoft;
            }
            else
            {
                bindingForeground = Palette.TextPrimary;
                badgeText = string.Empty;
            }

            tooltip = $"{row.Label} ({row.ActionName})\nExpressão: {effective}";
        }

        row.Update(bindingLine, bindingForeground, badgeText, badgeForeground, badgeBackground, tooltip);
    }

    private void RefreshAxisRow(MapperActionRow row)
    {
        string original = OriginalInputExpression(row.ActionName);
        string effective = EffectiveInputFor(row.ActionName);
        AxisBinding.TryParseToken(effective, out PhysicalToken? token);
        bool hasPending = _pending.TryGetValue(row.ActionName, out PendingEdit? pending);
        bool mapped = token is not null;
        if (!mapped)
        {
            _unmappedCount++;
        }

        if (row.IsFeatured)
        {
            _featuredTotal++;
            if (mapped)
            {
                _featuredMapped++;
            }
        }

        string bindingLine;
        Brush bindingForeground;
        string badgeText;
        Brush badgeForeground = Brushes.Transparent;
        Brush badgeBackground = Brushes.Transparent;
        string tooltip;

        if (hasPending && pending is not null)
        {
            bindingLine = DescribeAxis(pending.Token);
            bindingForeground = Palette.Accent;
            badgeText = pending.Token is null ? "Limpar" : "Pendente";
            badgeForeground = Palette.Accent;
            badgeBackground = Palette.AccentSoft;
            tooltip = $"Alteração pendente (ainda não gravada).\nNo arquivo: {ShowEmpty(original)}\nDepois de aplicar: {ShowEmpty(effective)}";
        }
        else
        {
            bindingLine = DescribeAxis(token);
            if (token is null)
            {
                bindingForeground = Palette.TextMuted;
                badgeText = "Sem eixo";
                badgeForeground = Palette.Warning;
                badgeBackground = Palette.WarningSoft;
            }
            else
            {
                bindingForeground = Palette.TextPrimary;
                badgeText = string.Empty;
            }

            tooltip = $"{row.Label} ({row.ActionName})\nExpressão: {ShowEmpty(effective)}";
        }

        row.Update(bindingLine, bindingForeground, badgeText, badgeForeground, badgeBackground, tooltip);
    }

    private static string ShowEmpty(string expression) => expression.Length == 0 ? "(vazia)" : expression;

    private string DescribeAxis(PhysicalToken? token)
    {
        if (token is null)
        {
            return "Sem eixo analógico";
        }

        string device = DeviceNameForSlot(token.Slot);
        return device.Length == 0 ? token.DisplayWithSlot : $"{device} · {token.DisplayWithSlot}";
    }

    private string DeviceNameForSlot(string slot)
    {
        if (_load is not { IsValid: true } || _load.Document is null)
        {
            return string.Empty;
        }

        ControlsDevice? declared = _load.Document.Devices.FirstOrDefault(d => string.Equals(d.Slot, slot, StringComparison.OrdinalIgnoreCase));
        if (declared is null)
        {
            return string.Empty;
        }

        InputDeviceInfo? match = _devices.FirstOrDefault(d =>
            string.Equals(d.InstanceGuid, declared.InstanceGuid, StringComparison.OrdinalIgnoreCase)
            && string.Equals(d.ProductGuid, declared.ProductGuid, StringComparison.OrdinalIgnoreCase));
        match ??= _devices.FirstOrDefault(d => string.Equals(d.ProductGuid, declared.ProductGuid, StringComparison.OrdinalIgnoreCase));
        return match?.Name ?? string.Empty;
    }

    private void RebuildCategoryChips()
    {
        _suppressCategoryCheck = true;
        try
        {
            CategoryPanel.Children.Clear();
            int featuredCount = _rows.Count(r => r.IsFeatured);
            if (featuredCount > 0)
            {
                AddCategoryChip("Principais", FeaturedFilter, featuredCount);
            }

            AddCategoryChip("Todas", string.Empty, _rows.Count);
            foreach (string category in MappingCategories.Order)
            {
                int count = _rows.Count(r => string.Equals(r.Category, category, StringComparison.Ordinal));
                if (count > 0)
                {
                    AddCategoryChip(category, category, count);
                }
            }

            foreach (string category in _rows.Select(r => r.Category).Distinct(StringComparer.Ordinal).Where(c => !MappingCategories.Order.Contains(c)))
            {
                AddCategoryChip(category, category, _rows.Count(r => string.Equals(r.Category, category, StringComparison.Ordinal)));
            }
        }
        finally
        {
            _suppressCategoryCheck = false;
        }
    }

    private void AddCategoryChip(string label, string category, int count)
    {
        var chip = new RadioButton
        {
            Content = $"{label} · {count}",
            Tag = category,
            GroupName = "MapperCategory",
            Style = (Style)FindResource("ChipStyle"),
            IsChecked = string.Equals(category, _selectedCategory, StringComparison.Ordinal),
        };
        chip.Checked += CategoryChip_Checked;
        CategoryPanel.Children.Add(chip);
    }

    private void CategoryChip_Checked(object sender, RoutedEventArgs e)
    {
        if (_suppressCategoryCheck || sender is not RadioButton { Tag: string category })
        {
            return;
        }

        if (string.Equals(category, _selectedCategory, StringComparison.Ordinal))
        {
            return;
        }

        _selectedCategory = category;
        ApplyFilter();
        RenderHeaderCounts();
        RenderDetail();
        UpdateApplyUi();
    }

    private void ApplyFilter()
    {
        string[] terms = SearchText.Terms(SearchBox.Text);
        List<MapperActionRow> filtered = _rows
            .Where(r => MatchesSelectedCategory(r) && r.Matches(terms))
            .ToList();

        bool hadSelection = _selectedRow is not null || !string.IsNullOrEmpty(_selectedActionName);
        _suppressActionSelection = true;
        try
        {
            ActionsList.ItemsSource = filtered;
            MapperActionRow? match = _selectedActionName is null
                ? null
                : filtered.FirstOrDefault(r => string.Equals(r.ActionName, _selectedActionName, StringComparison.Ordinal));
            ActionsList.SelectedItem = match;
            _selectedRow = match;
            if (match is not null)
            {
                _selectedActionName = match.ActionName;
            }
            else if (hadSelection)
            {
                _selectedActionName = null;
                StopCaptureCore();
                _captureMessage = null;
                _captureFeedback = null;
            }
        }
        finally
        {
            _suppressActionSelection = false;
        }

        ActionsEmptyText.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ActionsEmptyText.Text = _rows.Count == 0
            ? (_load is { IsValid: false }
                ? "O perfil selecionado não tem um controls.sii válido para mapear."
                : "Nenhuma ação editável disponível neste controls.sii.")
            : "Nenhuma ação ou eixo encontrado com essa busca ou categoria.";
    }

    private bool MatchesSelectedCategory(MapperActionRow row)
    {
        if (_selectedCategory.Length == 0)
        {
            return true;
        }

        return _selectedCategory == FeaturedFilter
            ? row.IsFeatured
            : string.Equals(row.Category, _selectedCategory, StringComparison.Ordinal);
    }

    private void RenderAll()
    {
        RenderProfilesState();
        RenderHeaderCounts();
        RenderPending();
        RenderDetail();
        UpdateApplyUi();
    }

    private void RenderProfilesState()
    {
        ProfilesEmptyText.Visibility = _profileRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        if (_profileRows.Count == 0)
        {
            ProfileHintText.Text = "Nenhum perfil encontrado. Ajuste a pasta do ETS2 na barra superior (aba Controles) e clique em Atualizar.";
            ProfileHintText.Foreground = Palette.Warning;
        }
        else if (ProfilesList.SelectedItem is not ProfileRow row)
        {
            ProfileHintText.Text = "Selecione o perfil cujo controls.sii será editado.";
            ProfileHintText.Foreground = Palette.TextSecondary;
        }
        else if (_load is { IsValid: false })
        {
            ProfileHintText.Text = _load.Error ?? "O controls.sii deste perfil não pôde ser lido.";
            ProfileHintText.Foreground = Palette.Warning;
        }
        else
        {
            ProfileHintText.Text = $"Editando \"{row.Name}\" ({row.KindLabel}) — as alterações vão para o controls.sii deste perfil.";
            ProfileHintText.Foreground = Palette.TextSecondary;
        }

        if (_gameRunning)
        {
            MapperGameStateText.Text = "Jogo aberto — feche o ETS2 para aplicar alterações";
            MapperGameStateText.Foreground = Palette.Danger;
        }
        else
        {
            MapperGameStateText.Text = "Jogo fechado — pronto para aplicar";
            MapperGameStateText.Foreground = Palette.Success;
        }

        if (_deviceError is not null)
        {
            MapperDevicesText.Text = $"DirectInput indisponível: {_deviceError}";
            MapperDevicesText.Foreground = Palette.Warning;
            MapperDevicesText.ToolTip = _deviceError;
        }
        else if (_devices.Count == 0)
        {
            MapperDevicesText.Text = "Nenhum dispositivo DirectInput detectado. Conecte o volante e clique em Atualizar na barra superior.";
            MapperDevicesText.Foreground = Palette.Warning;
            MapperDevicesText.ToolTip = null;
        }
        else
        {
            string names = string.Join(", ", _devices.Select(d => d.Name));
            MapperDevicesText.Text = $"DirectInput ({_devices.Count}): {names}";
            MapperDevicesText.Foreground = Palette.TextSecondary;
            MapperDevicesText.ToolTip = string.Join("\n", _devices.Select(d => $"• {d.Name} — {d.VidPidLabel}\n  {d.InstanceGuid}"));
        }

        bool canPreset = _load is { IsValid: true } && !_gameRunning;
        SavePresetButton.IsEnabled = canPreset;
        UpdatePresetButton.IsEnabled = canPreset;
    }

    private void RenderHeaderCounts()
    {
        if (_rows.Count == 0)
        {
            ActionsCountText.Text = "Nenhuma ação editável";
            ActionsCountText.Foreground = Palette.TextSecondary;
            FeaturedCountText.Text = string.Empty;
            FeaturedCountText.Visibility = Visibility.Collapsed;
            return;
        }

        string text = $"{_rows.Count} ações e eixos disponíveis · {_unmappedCount} sem vínculo físico";
        if (_pending.Count > 0)
        {
            text += _pending.Count == 1 ? " · 1 pendente" : $" · {_pending.Count} pendentes";
        }

        ActionsCountText.Text = text;
        ActionsCountText.Foreground = Palette.TextSecondary;

        if (_featuredTotal > 0)
        {
            FeaturedCountText.Text = $"Principais: {_featuredMapped} de {_featuredTotal} mapeados";
            FeaturedCountText.Visibility = Visibility.Visible;
        }
        else
        {
            FeaturedCountText.Text = string.Empty;
            FeaturedCountText.Visibility = Visibility.Collapsed;
        }
    }

    private void RenderPending()
    {
        var rows = new List<MapperPendingRow>();
        foreach (MapperActionRow row in _rows)
        {
            if (_pending.TryGetValue(row.ActionName, out PendingEdit? edit))
            {
                rows.Add(BuildPendingRow(edit, row.Label));
            }
        }

        foreach (PendingEdit edit in _pending.Values)
        {
            if (_rows.Any(r => string.Equals(r.ActionName, edit.ActionName, StringComparison.Ordinal)))
            {
                continue;
            }

            rows.Add(BuildPendingRow(edit, PendingDisplayName(edit)));
        }

        PendingList.ItemsSource = rows;
        PendingCountText.Text = _pending.Count == 0 ? "Nenhuma" : (_pending.Count == 1 ? "1 alteração" : $"{_pending.Count} alterações");
        PendingScroll.Visibility = _pending.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PendingEmptyText.Visibility = _pending.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string PendingDisplayName(PendingEdit edit) =>
        edit.IsAxis
            ? MappingAxisCatalog.DisplayName(edit.ActionName)
            : MappingCatalog.DisplayName(edit.ActionName);

    private static MapperPendingRow BuildPendingRow(PendingEdit edit, string label) =>
        new(
            edit.ActionName,
            label,
            edit.IsAxis
                ? (edit.Token is null ? "Remover o eixo analógico" : $"Vincular {edit.Token.DisplayWithSlot}")
                : (edit.Token is null ? "Remover o botão/POV físico" : $"Vincular {edit.Token.DisplayWithSlot}"),
            edit.Token is null ? Palette.Warning : Palette.Accent);

    private void UpdateApplyUi()
    {
        bool valid = _load is { IsValid: true };
        bool hasPending = _pending.Count > 0;

        bool staleVisible = _staleHash is not null && hasPending;
        StaleBanner.Visibility = staleVisible ? Visibility.Visible : Visibility.Collapsed;
        if (staleVisible)
        {
            StaleBannerText.Text = _staleInvalid
                ? $"O controls.sii deste perfil ficou inválido ou foi removido do disco. Suas {_pending.Count} alteração(ões) pendente(s) foram mantidas sobre a versão antiga; recarregue o perfil para ver o estado atual (as pendências serão descartadas)."
                : $"O controls.sii deste perfil mudou no disco desde que foi carregado (o jogo ou outro programa pode ter alterado o arquivo). Suas {_pending.Count} alteração(ões) pendente(s) foram mantidas sobre a versão antiga; recarregue o perfil para aplicar sobre a versão atual (as pendências serão descartadas).";
        }

        ApplyButton.Content = hasPending ? $"Aplicar mudanças ({_pending.Count})" : "Aplicar mudanças";
        ApplyButton.IsEnabled = valid && hasPending && !_gameRunning;
        DiscardButton.IsEnabled = hasPending;

        if (!valid)
        {
            ApplyHintText.Text = "Selecione um perfil com controls.sii válido para mapear.";
        }
        else if (_gameRunning)
        {
            ApplyHintText.Text = "O jogo está aberto. Feche o Euro Truck Simulator 2 para aplicar as alterações.";
        }
        else if (hasPending)
        {
            ApplyHintText.Text = "Nada foi alterado ainda. Ao aplicar: prévia com tudo o que muda, backup automático do controls.sii, escrita atômica, validação e rollback em caso de falha.";
        }
        else
        {
            ApplyHintText.Text = "Nenhuma alteração pendente. Capture um botão/POV ou um eixo e clique em Aplicar mudanças.";
        }
    }

    private void RenderDetail()
    {
        MapperActionRow? row = _selectedRow;
        bool valid = _load is { IsValid: true } && row is not null && _rows.Contains(row);
        DetailEmptyText.Visibility = valid ? Visibility.Collapsed : Visibility.Visible;
        DetailContent.Visibility = valid ? Visibility.Visible : Visibility.Collapsed;

        if (!valid)
        {
            DetailEmptyText.Text = _load is { IsValid: false }
                ? "O perfil selecionado não tem um controls.sii válido para mapear."
                : "Selecione uma ação ou eixo na lista para ver e alterar o vínculo.";
            DetailTokensPanel.Children.Clear();
            ConflictSection.Visibility = Visibility.Collapsed;
            ConflictList.Children.Clear();
            DetailPendingBox.Visibility = Visibility.Collapsed;
            UpdateCaptureUi();
            return;
        }

        if (row!.IsAxis)
        {
            RenderAxisDetail(row);
            UpdateCaptureUi();
            return;
        }

        MappingActionBinding binding = row.Binding!;
        string action = row.ActionName;
        string effective = EffectiveFor(action);
        BindingExpressionInfo info = BindingExpression.Analyze(effective);
        bool hasPending = _pending.TryGetValue(action, out PendingEdit? pending);

        DetailTitle.Text = row.Label;
        DetailCategoryText.Text = row.Category;
        DetailNameText.Text = action;
        DetailHintText.Text = binding.Definition.Hint ?? string.Empty;
        DetailHintText.Visibility = string.IsNullOrWhiteSpace(binding.Definition.Hint) ? Visibility.Collapsed : Visibility.Visible;
        DetailBindingLabel.Text = "BOTÃO / POV ATUAL";
        DetailExpressionLabel.Text = "EXPRESSÃO NO CONTROLS.SII";
        ConflictSectionLabel.Text = "BOTÃO EM USO POR OUTRA AÇÃO";

        DetailTokensPanel.Children.Clear();
        if (info.BindableTokens.Count == 0)
        {
            DetailTokensPanel.Visibility = Visibility.Collapsed;
            DetailNoTokenText.Visibility = Visibility.Visible;
            DetailNoTokenText.Text = info.PhysicalTokens.Count > 0
                ? "Sem botão/POV: a ação usa apenas eixos analógicos."
                : "Sem botão/POV físico — a ação usa apenas teclado, mouse ou interface.";
        }
        else
        {
            DetailTokensPanel.Visibility = Visibility.Visible;
            DetailNoTokenText.Visibility = Visibility.Collapsed;
            foreach (PhysicalToken token in info.BindableTokens)
            {
                DetailTokensPanel.Children.Add(BuildTokenChip(token, hasPending));
            }
        }

        DetailPendingBox.Visibility = hasPending ? Visibility.Visible : Visibility.Collapsed;
        if (hasPending && pending is not null)
        {
            DetailPendingText.Text = pending.Token is null
                ? "O botão/POV físico desta ação será removido ao aplicar. Teclado, mouse e termos semantical continuam funcionando."
                : $"Será vinculado {pending.Token.DisplayWithSlot} ao aplicar. Nada foi gravado ainda.";
        }

        DetailExpressionText.Text = effective.Length == 0 ? "(vazia)" : effective;
        DetailExpressionText.Foreground = hasPending ? Palette.Accent : Palette.TextSecondary;
        bool hasAxis = info.PhysicalTokens.Any(t => !t.IsBindable);
        DetailExpressionNote.Text = hasPending
            ? "Prévia de como a expressão ficará depois de aplicar — o arquivo ainda não foi alterado."
            : hasAxis
                ? "A expressão usa eixos analógicos além de botões. Ao capturar ou limpar, os eixos também saem e o vínculo fica só com o botão/POV capturado (ou sem termo físico)."
                : "Somente o termo de botão/POV do joystick é alterado. Teclado, mouse, interface e termos semantical ficam como estão.";

        RenderConflicts(action, info);
        UpdateCaptureUi();
    }

    private void RenderAxisDetail(MapperActionRow row)
    {
        MappingAxisBinding binding = row.AxisBinding!;
        string inputName = row.ActionName;
        string effective = EffectiveInputFor(inputName);
        AxisBinding.TryParseToken(effective, out PhysicalToken? token);
        bool hasPending = _pending.TryGetValue(inputName, out PendingEdit? pending);

        DetailTitle.Text = row.Label;
        DetailCategoryText.Text = row.Category;
        DetailNameText.Text = inputName;
        DetailHintText.Text = binding.Definition.Hint ?? string.Empty;
        DetailHintText.Visibility = string.IsNullOrWhiteSpace(binding.Definition.Hint) ? Visibility.Collapsed : Visibility.Visible;
        DetailBindingLabel.Text = "EIXO ATUAL";
        DetailExpressionLabel.Text = "EXPRESSÃO NO CONTROLS.SII (LINHA INPUT)";

        DetailTokensPanel.Children.Clear();
        if (token is null)
        {
            DetailTokensPanel.Visibility = Visibility.Collapsed;
            DetailNoTokenText.Visibility = Visibility.Visible;
            DetailNoTokenText.Text = "Sem eixo analógico — a linha input está vazia.";
        }
        else
        {
            DetailTokensPanel.Visibility = Visibility.Visible;
            DetailNoTokenText.Visibility = Visibility.Collapsed;
            DetailTokensPanel.Children.Add(BuildTokenChip(token, hasPending));
            string device = DeviceNameForSlot(token.Slot);
            if (device.Length > 0)
            {
                DetailTokensPanel.Children.Add(new Border
                {
                    Background = Palette.SurfaceAlt,
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(9, 5, 9, 5),
                    Margin = new Thickness(0, 0, 6, 6),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = device,
                        FontSize = 12,
                        Foreground = Palette.TextSecondary,
                    },
                });
            }
        }

        DetailPendingBox.Visibility = hasPending ? Visibility.Visible : Visibility.Collapsed;
        if (hasPending && pending is not null)
        {
            DetailPendingText.Text = pending.Token is null
                ? "O eixo analógico desta função será removido ao aplicar (a linha input fica vazia). Nada foi gravado ainda."
                : $"Será vinculado {pending.Token.DisplayWithSlot} a esta função ao aplicar. Nada foi gravado ainda.";
        }

        DetailExpressionText.Text = effective.Length == 0 ? "(vazia)" : effective;
        DetailExpressionText.Foreground = hasPending ? Palette.Accent : Palette.TextSecondary;
        DetailExpressionNote.Text = hasPending
            ? "Prévia de como a linha input ficará depois de aplicar — o arquivo ainda não foi alterado."
            : "Somente o eixo da linha input é alterado. As expressões mix (steering, aforward, abackward, clutch), as constantes de inversão e as zonas mortas continuam como estão.";

        RenderAxisConflicts(inputName, token);
    }

    private static Border BuildTokenChip(PhysicalToken token, bool pending)
    {
        return new Border
        {
            Background = pending ? Palette.AccentSoft : Palette.SurfaceAlt,
            BorderBrush = pending ? Palette.Accent : Palette.SurfaceHover,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(9, 5, 9, 5),
            Margin = new Thickness(0, 0, 6, 6),
            Child = new TextBlock
            {
                Text = token.DisplayWithSlot,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = pending ? Palette.Accent : Palette.TextPrimary,
            },
        };
    }

    private void RenderConflicts(string action, BindingExpressionInfo info)
    {
        ConflictList.Children.Clear();
        if (_load is not { IsValid: true } || _load.Document is null || info.BindableTokens.Count == 0)
        {
            ConflictSection.Visibility = Visibility.Collapsed;
            return;
        }

        var rows = new List<(PhysicalToken Token, BindingConflict Conflict)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (PhysicalToken token in info.BindableTokens)
        {
            foreach (BindingConflict conflict in BindingConflicts.Find(_load.Document, action, token, _effectiveExpressions))
            {
                if (seen.Add($"{conflict.ActionName}|{token.Binding}"))
                {
                    rows.Add((token, conflict));
                }
            }
        }

        if (rows.Count == 0)
        {
            ConflictSection.Visibility = Visibility.Collapsed;
            return;
        }

        ConflictSection.Visibility = Visibility.Visible;
        foreach ((PhysicalToken token, BindingConflict conflict) in rows)
        {
            ConflictList.Children.Add(BuildConflictCard(token, conflict));
        }
    }

    private void RenderAxisConflicts(string inputName, PhysicalToken? token)
    {
        ConflictList.Children.Clear();
        if (_load is not { IsValid: true } || _load.Document is null || token is null)
        {
            ConflictSection.Visibility = Visibility.Collapsed;
            return;
        }

        IReadOnlyList<BindingConflict> conflicts = AxisConflicts.Find(_load.Document, inputName, token, _effectiveInputs);
        if (conflicts.Count == 0)
        {
            ConflictSection.Visibility = Visibility.Collapsed;
            return;
        }

        ConflictSectionLabel.Text = "EIXO EM USO POR OUTRA FUNÇÃO";
        ConflictSection.Visibility = Visibility.Visible;
        foreach (BindingConflict conflict in conflicts)
        {
            ConflictList.Children.Add(BuildConflictCard(token, conflict, isAxis: true));
        }
    }

    private Border BuildConflictCard(PhysicalToken token, BindingConflict conflict, bool isAxis = false)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        text.Children.Add(new TextBlock
        {
            Text = conflict.DisplayName,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });
        text.Children.Add(new TextBlock
        {
            Text = $"Usa {token.DisplayWithSlot} · {conflict.Expression}",
            FontSize = 10.5,
            FontFamily = new FontFamily("Consolas"),
            Foreground = Palette.TextMuted,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0),
        });
        if (!conflict.Editable)
        {
            text.Children.Add(new TextBlock
            {
                Text = isAxis
                    ? "Expressão composta: não pode ser alterada pelo mapeador. Ajuste-a manualmente no jogo."
                    : "Expressão composta (memory(), modifier() ou conta): não pode ser alterada pelo mapeador. Ajuste-a manualmente no jogo.",
                FontSize = 11,
                Foreground = Palette.Warning,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0),
            });
        }

        Grid.SetColumn(text, 0);
        grid.Children.Add(text);

        if (conflict.Editable)
        {
            var button = new Button
            {
                Content = isAxis ? "Limpar eixo" : "Limpar botão",
                Style = (Style)FindResource("SmallButtonStyle"),
                Tag = conflict.ActionName,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = isAxis
                    ? $"Remove o eixo analógico de \"{conflict.DisplayName}\" (fica pendente até aplicar), liberando-o para a função selecionada."
                    : $"Remove o botão/POV físico de \"{conflict.DisplayName}\" (fica pendente até aplicar), liberando-o para a ação selecionada.",
            };
            button.Click += ClearConflict_Click;
            Grid.SetColumn(button, 1);
            grid.Children.Add(button);
        }
        else
        {
            var pill = new Border
            {
                Background = Palette.WarningSoft,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 3, 8, 3),
                VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock
                {
                    Text = "Não editável",
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Palette.Warning,
                },
            };
            Grid.SetColumn(pill, 1);
            grid.Children.Add(pill);
        }

        return new Border
        {
            Background = Palette.SurfaceAlt,
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(9, 7, 9, 7),
            Margin = new Thickness(0, 0, 0, 5),
            Child = grid,
        };
    }

    private void UpdateCaptureUi()
    {
        bool valid = _load is { IsValid: true } && _selectedRow is not null && _rows.Contains(_selectedRow);
        bool isAxisRow = valid && _selectedRow!.IsAxis;
        CaptureButton.IsEnabled = valid;
        CaptureButton.Content = IsCapturing
            ? "Cancelar captura"
            : isAxisRow ? "Capturar eixo" : "Capturar botão ou POV";
        ClearButton.Content = isAxisRow ? "Limpar eixo" : "Limpar botão";

        bool canClear = false;
        if (valid)
        {
            if (isAxisRow)
            {
                AxisBinding.TryParseToken(EffectiveInputFor(_selectedRow!.ActionName), out PhysicalToken? token);
                canClear = token is not null || _pending.ContainsKey(_selectedRow.ActionName);
            }
            else
            {
                BindingExpressionInfo info = BindingExpression.Analyze(EffectiveFor(_selectedRow!.ActionName));
                canClear = info.PhysicalTokens.Count > 0 || _pending.ContainsKey(_selectedRow.ActionName);
            }
        }

        ClearButton.IsEnabled = valid && !IsCapturing && canClear;

        if (!valid)
        {
            CaptureStatusText.Text = string.Empty;
        }
        else if (IsCapturing)
        {
            string names = _captureSession is null ? string.Empty : string.Join(", ", _captureSession.DeviceNames);
            CaptureStatusText.Text = isAxisRow
                ? $"Capturando… Mova o volante ou pressione o acelerador, o freio ou a embreagem. Monitorando: {names}."
                : $"Capturando… Pressione o botão ou mova o POV no volante. Monitorando: {names}.";
            CaptureStatusText.Foreground = Palette.Accent;
        }
        else if (_captureMessage is not null)
        {
            CaptureStatusText.Text = _captureMessage;
            CaptureStatusText.Foreground = Palette.TextPrimary;
        }
        else if (isAxisRow)
        {
            AxisBinding.TryParseToken(EffectiveInputFor(_selectedRow!.ActionName), out PhysicalToken? token);
            CaptureStatusText.Text = token is null
                ? "Esta função ainda não tem eixo analógico. Clique em Capturar eixo e mova o controle no volante ou nos pedais."
                : "Clique em Capturar eixo e mova o novo controle no volante ou nos pedais, ou em Limpar eixo para deixar a linha input vazia.";
            CaptureStatusText.Foreground = Palette.TextSecondary;
        }
        else
        {
            BindingExpressionInfo info = BindingExpression.Analyze(EffectiveFor(_selectedRow!.ActionName));
            CaptureStatusText.Text = info.BindableTokens.Count == 0
                ? "Esta ação ainda não tem botão/POV físico. Clique em Capturar e pressione o botão no volante."
                : "Clique em Capturar e pressione o novo botão/POV no volante, ou em Limpar botão para remover o vínculo físico.";
            CaptureStatusText.Foreground = Palette.TextSecondary;
        }

        CaptureFeedbackBox.Visibility = string.IsNullOrWhiteSpace(_captureFeedback) ? Visibility.Collapsed : Visibility.Visible;
        CaptureFeedbackText.Text = _captureFeedback ?? string.Empty;
    }

    // ---------------------------------------------------------------- eventos de seleção / filtro

    private void ProfilesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressProfileSelection)
        {
            return;
        }

        string? newKey = (ProfilesList.SelectedItem as ProfileRow)?.Key;
        if (string.Equals(newKey, _selectedKey, StringComparison.Ordinal))
        {
            return;
        }

        if (_pending.Count > 0)
        {
            string targetName = (ProfilesList.SelectedItem as ProfileRow)?.Name ?? "selecionado";
            bool confirm = MessageDialog.Confirm(
                Window.GetWindow(this),
                "Trocar de perfil",
                $"Trocar para o perfil \"{targetName}\"?",
                $"Há {_pending.Count} alteração(ões) pendente(s) no perfil atual que ainda não foram gravadas no controls.sii. Elas serão descartadas.",
                "Descartar e trocar",
                danger: true);
            if (!confirm)
            {
                _suppressProfileSelection = true;
                try
                {
                    ProfilesList.SelectedItem = _profileRows.FirstOrDefault(r => string.Equals(r.Key, _selectedKey, StringComparison.Ordinal));
                }
                finally
                {
                    _suppressProfileSelection = false;
                }

                return;
            }
        }

        ResetEditingState();
        _selectedKey = newKey;
        ReloadSelectedProfile(discardPending: true);
    }

    private void ActionsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressActionSelection)
        {
            return;
        }

        MapperActionRow? row = ActionsList.SelectedItem as MapperActionRow;
        if (ReferenceEquals(row, _selectedRow))
        {
            return;
        }

        StopCaptureCore();
        _selectedRow = row;
        _selectedActionName = row?.ActionName;
        _captureMessage = null;
        _captureFeedback = null;
        RenderDetail();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (SearchPlaceholder is null || ActionsList is null)
        {
            return;
        }

        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        ApplyFilter();
        RenderDetail();
        UpdateApplyUi();
    }

    private void RemovePending_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string action } || string.IsNullOrWhiteSpace(action))
        {
            return;
        }

        StopCaptureCore();
        bool hasPending = _pending.TryGetValue(action, out PendingEdit? removedEdit);
        string displayName = hasPending && removedEdit is not null ? PendingDisplayName(removedEdit) : action;
        bool removed = _pending.Remove(action);
        _captureFeedback = null;
        _captureMessage = removed
            ? $"Alteração pendente de {displayName} descartada."
            : null;
        RefreshAfterPendingChange();
        UpdateCaptureUi();
    }

    private void ClearConflict_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string action } || string.IsNullOrWhiteSpace(action))
        {
            return;
        }

        StopCaptureCore();
        bool isAxis = MappingAxisCatalog.Find(action) is not null;
        string displayName = isAxis ? MappingAxisCatalog.DisplayName(action) : MappingCatalog.DisplayName(action);
        string? error = isAxis ? SetPendingForAxis(action, null) : SetPendingForAction(action, null);
        if (error is not null)
        {
            _captureFeedback = error;
            UpdateCaptureUi();
            return;
        }

        bool nowCleared = _pending.TryGetValue(action, out PendingEdit? edit) && edit.Token is null;
        _captureMessage = nowCleared
            ? isAxis
                ? $"O eixo de {displayName} foi removido (pendente). Clique em Aplicar mudanças para gravar."
                : $"O botão físico de {displayName} foi removido (pendente). Clique em Aplicar mudanças para gravar."
            : isAxis
                ? $"{displayName} já não tinha eixo analógico para remover."
                : $"{displayName} já não tinha botão físico para remover.";
        _captureFeedback = null;
        UpdateCaptureUi();
    }

    private void ReloadStale_Click(object sender, RoutedEventArgs e)
    {
        if (_pending.Count > 0)
        {
            bool confirm = MessageDialog.Confirm(
                Window.GetWindow(this),
                "Recarregar perfil",
                "Recarregar o controls.sii do disco?",
                $"Suas {_pending.Count} alteração(ões) pendente(s) serão descartadas e a lista passará a mostrar o estado atual do arquivo.",
                "Recarregar e descartar",
                danger: true);
            if (!confirm)
            {
                return;
            }
        }

        ResetEditingState();
        ReloadSelectedProfile(discardPending: true);
    }

    // ---------------------------------------------------------------- pendências

    private string? SetPendingForAction(string action, PhysicalToken? token)
    {
        if (_load is not { IsValid: true } || _load.Document is null)
        {
            return "Nenhum controls.sii válido está carregado.";
        }

        ControlsLine? line = _load.Document.Find("mix", action);
        if (line is null)
        {
            return $"A ação '{MappingCatalog.DisplayName(action)}' não existe no controls.sii deste perfil.";
        }

        BindingExpressionInfo info = BindingExpression.Analyze(line.Expression);
        if (!info.IsEditable)
        {
            return $"A ação '{MappingCatalog.DisplayName(action)}' usa uma expressão composta e não pode ser editada pelo mapeador.";
        }

        if (token is not null && !token.IsBindable)
        {
            return "Esta ação só aceita botões e POVs; eixos analógicos são vinculados às funções da categoria Volante e pedais.";
        }

        string newExpression;
        try
        {
            newExpression = BindingExpression.SetPhysicalToken(line.Expression, token);
        }
        catch (MappingValidationException ex)
        {
            return ex.Message;
        }

        if (string.Equals(newExpression, line.Expression, StringComparison.Ordinal))
        {
            _pending.Remove(action);
        }
        else
        {
            _pending[action] = new PendingEdit(action, false, token);
        }

        RefreshAfterPendingChange();
        return null;
    }

    private string? SetPendingForAxis(string inputName, PhysicalToken? token)
    {
        if (_load is not { IsValid: true } || _load.Document is null)
        {
            return "Nenhum controls.sii válido está carregado.";
        }

        ControlsLine? line = _load.Document.Find("input", inputName);
        if (line is null)
        {
            return $"A função de eixo '{MappingAxisCatalog.DisplayName(inputName)}' não existe no controls.sii deste perfil.";
        }

        if (!AxisBinding.TryParseToken(line.Expression, out _))
        {
            return $"A linha input de '{MappingAxisCatalog.DisplayName(inputName)}' usa uma expressão composta e não pode ser editada pelo mapeador.";
        }

        if (token is not null && token.Kind != PhysicalTokenKind.Axis)
        {
            return "Linhas input só aceitam eixos analógicos; botões e POVs são vinculados a ações.";
        }

        string newExpression;
        try
        {
            newExpression = AxisBinding.SetToken(line.Expression, token);
        }
        catch (MappingValidationException ex)
        {
            return ex.Message;
        }

        if (string.Equals(newExpression, line.Expression, StringComparison.Ordinal))
        {
            _pending.Remove(inputName);
        }
        else
        {
            _pending[inputName] = new PendingEdit(inputName, true, token);
        }

        RefreshAfterPendingChange();
        return null;
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedRow is null || _load is not { IsValid: true })
        {
            return;
        }

        StopCaptureCore();
        MapperActionRow row = _selectedRow;
        string action = row.ActionName;
        string? error = row.IsAxis ? SetPendingForAxis(action, null) : SetPendingForAction(action, null);
        if (error is not null)
        {
            _captureFeedback = error;
            UpdateCaptureUi();
            return;
        }

        if (row.IsAxis)
        {
            _captureMessage = _pending.ContainsKey(action)
                ? $"Eixo analógico removido de {row.Label} (pendente). Clique em Aplicar mudanças para gravar."
                : $"{row.Label} já não tinha eixo analógico.";
        }
        else
        {
            _captureMessage = _pending.ContainsKey(action)
                ? $"Botão/POV físico removido de {row.Label} (pendente). Clique em Aplicar mudanças para gravar."
                : $"{row.Label} já não tinha botão/POV físico.";
        }

        _captureFeedback = null;
        UpdateCaptureUi();
    }

    private void Discard_Click(object sender, RoutedEventArgs e)
    {
        if (_pending.Count == 0)
        {
            return;
        }

        StopCaptureCore();
        bool confirm = MessageDialog.Confirm(
            Window.GetWindow(this),
            "Descartar alterações pendentes",
            _pending.Count == 1 ? "Descartar a alteração pendente?" : $"Descartar as {_pending.Count} alterações pendentes?",
            "Os vínculos capturados (botões/POVs e eixos) e ainda não aplicados serão perdidos. O controls.sii do perfil não foi alterado.",
            "Descartar",
            danger: true);
        if (!confirm)
        {
            return;
        }

        _pending.Clear();
        _captureMessage = null;
        _captureFeedback = null;
        if (_staleHash is not null)
        {
            _staleHash = null;
            _staleInvalid = false;
            ReloadSelectedProfile(discardPending: true);
        }
        else
        {
            RefreshAfterPendingChange();
            UpdateCaptureUi();
        }
    }

    // ---------------------------------------------------------------- captura DirectInput

    private void Capture_Click(object sender, RoutedEventArgs e)
    {
        if (IsCapturing)
        {
            StopCaptureCore();
            _captureMessage = "Captura cancelada. Nenhum vínculo foi alterado.";
            _captureFeedback = null;
            UpdateCaptureUi();
            return;
        }

        if (_load is not { IsValid: true } || _selectedRow is null)
        {
            return;
        }

        Window? window = Window.GetWindow(this);
        if (window is null)
        {
            return;
        }

        StartCapture(new WindowInteropHelper(window).Handle);
    }

    private void StartCapture(IntPtr windowHandle)
    {
        StopCaptureCore();
        _captureFeedback = null;
        _captureMessage = null;

        DirectInputCaptureSession session;
        try
        {
            session = DirectInputCaptureSession.Start(windowHandle);
        }
        catch (Exception ex)
        {
            _captureSession = null;
            _captureFeedback = $"Não foi possível iniciar a captura DirectInput: {ex.Message}";
            UpdateCaptureUi();
            return;
        }

        if (session.DeviceCount == 0)
        {
            string detail = session.Warnings.Count > 0
                ? string.Join(" ", session.Warnings)
                : "Nenhum dispositivo com botões, POV ou eixos foi encontrado.";
            session.Dispose();
            _captureSession = null;
            _captureFeedback = detail + " Conecte o volante/pedais, aguarde o Windows reconhecê-lo e clique em Atualizar na barra superior.";
            UpdateCaptureUi();
            return;
        }

        _captureSession = session;
        if (session.Warnings.Count > 0)
        {
            _captureFeedback = string.Join("\n", session.Warnings);
        }

        _captureTimer?.Start();
        UpdateCaptureUi();
    }

    private void StopCaptureCore()
    {
        _captureTimer?.Stop();
        DirectInputCaptureSession? session = _captureSession;
        _captureSession = null;
        if (session is not null)
        {
            try
            {
                session.Dispose();
            }
            catch
            {
                // melhor esforço ao soltar o DirectInput
            }
        }
    }

    private void CaptureTimer_Tick(object? sender, EventArgs e)
    {
        DirectInputCaptureSession? session = _captureSession;
        if (session is null)
        {
            return;
        }

        IReadOnlyList<CaptureSignal> signals;
        try
        {
            signals = session.Poll();
        }
        catch (Exception ex)
        {
            StopCaptureCore();
            _captureMessage = null;
            _captureFeedback = $"A captura DirectInput falhou: {ex.Message}";
            UpdateCaptureUi();
            return;
        }

        foreach (CaptureSignal signal in signals)
        {
            if (!SignalMatchesSelection(signal, out string? mismatchFeedback))
            {
                if (mismatchFeedback is not null && !string.Equals(_captureFeedback, mismatchFeedback, StringComparison.Ordinal))
                {
                    _captureFeedback = mismatchFeedback;
                    UpdateCaptureUi();
                }

                continue;
            }

            if (HandleSignal(signal))
            {
                return;
            }
        }
    }

    /// <summary>Um eixo só é aceito quando a linha selecionada é de eixo; botões/POV só para ações mix.</summary>
    private bool SignalMatchesSelection(CaptureSignal signal, out string? feedback)
    {
        feedback = null;
        MapperActionRow? row = _selectedRow;
        if (row is null)
        {
            return true;
        }

        if (row.IsAxis)
        {
            if (signal.Kind == CaptureSignalKind.Axis)
            {
                return true;
            }

            feedback = "Esta linha espera um eixo analógico. Mova o volante ou pressione o acelerador, o freio ou a embreagem (botões e POV são ignorados aqui).";
            return false;
        }

        if (signal.Kind != CaptureSignalKind.Axis)
        {
            return true;
        }

        feedback = "Eixo analógico detectado, mas esta ação espera um botão ou POV. Para vincular um eixo, selecione Volante, Acelerador, Freio ou Embreagem.";
        return false;
    }

    /// <summary>Trata um sinal novo; devolve true quando a captura deve terminar.</summary>
    private bool HandleSignal(CaptureSignal signal)
    {
        MapperActionRow? row = _selectedRow;
        if (_load is not { IsValid: true } || _load.Document is null || row is null)
        {
            StopCaptureCore();
            _captureMessage = "A captura foi encerrada porque a ação selecionada mudou.";
            _captureFeedback = null;
            UpdateCaptureUi();
            return true;
        }

        if (signal.Kind == CaptureSignalKind.DiagonalPov)
        {
            _captureFeedback = $"O POV {signal.Number} de \"{signal.Device.Name}\" foi movido na diagonal. O ETS2 usa só as quatro direções (cima, baixo, esquerda, direita) — solte o POV e mova para uma direção reta.";
            UpdateCaptureUi();
            return false;
        }

        if (row.IsAxis != (signal.Kind == CaptureSignalKind.Axis))
        {
            StopCaptureCore();
            _captureMessage = "A captura foi encerrada porque o tipo de vínculo selecionado mudou.";
            _captureFeedback = null;
            UpdateCaptureUi();
            return true;
        }

        CaptureResolution resolution = CaptureResolver.Resolve(signal.Device, _load.Document.Devices);
        if (!resolution.IsResolved || resolution.Slot is null)
        {
            _captureFeedback = CaptureResolver.DescribeFailure(signal.Device, resolution) ?? "Não foi possível identificar o dispositivo do controle capturado.";
            UpdateCaptureUi();
            return false;
        }

        PhysicalToken token;
        try
        {
            token = signal.Kind switch
            {
                CaptureSignalKind.Button => PhysicalToken.Button(resolution.Slot, signal.Number),
                CaptureSignalKind.PointOfView => PhysicalToken.PointOfView(resolution.Slot, signal.Number, signal.Direction ?? string.Empty),
                CaptureSignalKind.Axis => PhysicalToken.Axis(resolution.Slot, signal.AxisCode ?? throw new ArgumentException("Código do eixo ausente.")),
                _ => throw new ArgumentOutOfRangeException(nameof(signal)),
            };
        }
        catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
        {
            _captureFeedback = $"O controle capturado não pôde ser convertido em vínculo: {ex.Message}";
            UpdateCaptureUi();
            return false;
        }

        string action = row.ActionName;
        string label = row.Label;
        bool isAxis = row.IsAxis;
        bool sameAsOriginal;
        try
        {
            sameAsOriginal = isAxis
                ? string.Equals(AxisBinding.SetToken(OriginalInputExpression(action), token), OriginalInputExpression(action), StringComparison.Ordinal)
                : string.Equals(OriginalExpression(action), BindingExpression.SetPhysicalToken(OriginalExpression(action), token), StringComparison.Ordinal);
        }
        catch (MappingValidationException)
        {
            sameAsOriginal = false;
        }

        bool wasPending = _pending.ContainsKey(action);

        StopCaptureCore();
        string? error = isAxis ? SetPendingForAxis(action, token) : SetPendingForAction(action, token);
        if (error is not null)
        {
            _captureMessage = null;
            _captureFeedback = error;
            UpdateCaptureUi();
            return true;
        }

        string what = isAxis ? "eixo" : "botão/POV";
        _captureFeedback = null;
        _captureMessage = _pending.ContainsKey(action)
            ? $"Capturado: {token.DisplayWithSlot} vinculado a {label}. Clique em Aplicar mudanças para gravar."
            : sameAsOriginal
                ? $"O {token.DisplayWithSlot} já é o {what} de {label}. Nenhuma alteração pendente."
                : wasPending
                    ? $"O vínculo de {label} voltou ao original. Nenhuma alteração pendente."
                    : $"O {token.DisplayWithSlot} já é o {what} de {label}. Nenhuma alteração pendente.";
        UpdateCaptureUi();
        return true;
    }

    // ---------------------------------------------------------------- aplicar

    private bool IsGameRunningNow()
    {
        try
        {
            return _probe is not null && _probe.IsRunning();
        }
        catch
        {
            return _gameRunning;
        }
    }

    private void ShowGameRunningDialog()
    {
        MessageDialog.Error(
            Window.GetWindow(this),
            "O jogo está aberto",
            "Feche o Euro Truck Simulator 2 antes de salvar, aplicar ou restaurar controles.",
            "O jogo mantém os arquivos de configuração em uso e pode sobrescrever alterações feitas enquanto está em execução.");
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (_load is not { IsValid: true } || _pending.Count == 0 || _editService is null || _deviceProvider is null)
        {
            return;
        }

        StopCaptureCore();
        _captureMessage = null;
        _captureFeedback = null;

        Ets2Profile target = _load.Profile;
        string expectedHash = _load.Sha256 ?? string.Empty;
        List<BindingEdit> edits = _pending.Values.Where(p => !p.IsAxis).Select(p => new BindingEdit(p.ActionName, p.Token)).ToList();
        List<AxisEdit> axisEdits = _pending.Values.Where(p => p.IsAxis).Select(p => new AxisEdit(p.ActionName, p.Token)).ToList();

        ControlsEditPlan BuildPlan()
        {
            DeviceScanResult scan = _deviceProvider.Scan();
            _devices = scan.Devices;
            _deviceError = scan.Error;
            return _planner.BuildPlan(target, expectedHash, edits, _devices, IsGameRunningNow(), _deviceError, axisEdits);
        }

        ControlsEditPlan initialPlan;
        try
        {
            initialPlan = BuildPlan();
        }
        catch (ApplyConflictException ex)
        {
            MessageDialog.Error(Window.GetWindow(this), "Prévia desatualizada", ex.Message);
            ReloadAfterExternalChange();
            return;
        }
        catch (Exception ex) when (ex is MappingValidationException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            MessageDialog.Error(Window.GetWindow(this), "Não foi possível preparar a prévia", ex.Message);
            RenderAll();
            return;
        }

        Window? owner = Window.GetWindow(this);
        var preview = new MappingPreviewWindow(initialPlan, BuildPlan, plan => _editService.Apply(plan)) { Owner = owner };
        bool? applied = preview.ShowDialog();

        if (preview.Failure is not null)
        {
            HandleApplyFailure(preview.Failure);
            return;
        }

        if (applied == true && preview.Result is { } result)
        {
            _pending.Clear();
            _staleHash = null;
            _staleInvalid = false;
            _captureMessage = null;
            _captureFeedback = null;
            DataChanged?.Invoke(_selectedKey, result.Backup?.Id, null);
            ShowApplySuccess(result);
            return;
        }

        // Cancelada: as pendências continuam; só atualiza o estado do jogo e os dispositivos.
        SetGameRunning(IsGameRunningNow());
        RefreshAllRows();
        RenderAll();
    }

    private void HandleApplyFailure(Exception ex)
    {
        Window? owner = Window.GetWindow(this);
        switch (ex)
        {
            case GameRunningException:
                _gameRunning = true;
                ShowGameRunningDialog();
                RenderAll();
                break;
            case ApplyConflictException:
                MessageDialog.Error(owner, "Prévia desatualizada", ex.Message);
                ReloadAfterExternalChange();
                break;
            case ApplyFailedException:
                MessageDialog.Error(owner, "Falha ao aplicar as alterações", ex.Message, ex.InnerException?.Message);
                ReloadAfterExternalChange();
                break;
            default:
                MessageDialog.Error(owner, "Falha ao aplicar as alterações", ex.Message);
                ReloadAfterExternalChange();
                break;
        }
    }

    private void ReloadAfterExternalChange()
    {
        _pending.Clear();
        _staleHash = null;
        _staleInvalid = false;
        _captureMessage = null;
        _captureFeedback = null;
        ReloadSelectedProfile(discardPending: true);
        DataChanged?.Invoke(_selectedKey, null, null);
    }

    private void ShowApplySuccess(ControlsEditResult result)
    {
        ControlsEditPlan plan = result.Plan;
        var details = new List<string>();
        details.Add("Vínculos alterados:");
        foreach (BindingChange change in plan.ChangedBindings)
        {
            details.Add($"  • {change.Label} ({change.Action}): {change.Summary}");
        }

        foreach (AxisChange change in plan.ChangedAxisBindings)
        {
            details.Add($"  • {change.Label} ({change.InputName}) [eixo]: {change.Summary}");
        }

        List<DeviceRemapStatus> updated = plan.UpdatedGuids.ToList();
        if (updated.Count > 0)
        {
            details.Add(string.Empty);
            details.Add("GUIDs de instância atualizados (dispositivo mudou de porta USB):");
            details.AddRange(updated.Select(d => $"  • {d.Slot} ({d.DisplayName}): {d.OldInstanceGuid} → {d.EffectiveInstanceGuid}"));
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

        if (plan.Warnings.Count > 0)
        {
            details.Add(string.Empty);
            details.Add("Avisos:");
            details.AddRange(plan.Warnings.Select(w => $"  • {w}"));
        }

        details.Add(string.Empty);
        details.Add("Abra o ETS2 e confira Opções → Controles. Para levar estes vínculos para perfis novos, use \"Atualizar preset existente…\" ou \"Salvar como novo preset\".");

        int count = plan.ChangedBindingsCount;
        MessageDialog.Info(
            Window.GetWindow(this),
            "Controles atualizados",
            count == 1
                ? $"1 vínculo do controls.sii de \"{plan.Target.Name}\" foi atualizado."
                : $"{count} vínculos do controls.sii de \"{plan.Target.Name}\" foram atualizados.",
            string.Join("\n", details));
    }

    // ---------------------------------------------------------------- presets

    private bool CheckGameClosedBeforePreset()
    {
        _gameRunning = IsGameRunningNow();
        if (!_gameRunning)
        {
            return true;
        }

        ShowGameRunningDialog();
        RenderAll();
        return false;
    }

    private bool ConfirmPresetWithoutPending(string verb)
    {
        if (_pending.Count == 0)
        {
            return true;
        }

        return MessageDialog.Confirm(
            Window.GetWindow(this),
            "Alterações pendentes",
            _pending.Count == 1 ? "Há 1 alteração pendente que ainda não foi gravada." : $"Há {_pending.Count} alterações pendentes que ainda não foram gravadas.",
            $"O preset será {verb} com o controls.sii atual do disco, sem essas alterações. Aplique as mudanças no mapeador antes de salvar o preset para incluí-las.",
            "Continuar sem aplicar");
    }

    private void SavePreset_Click(object sender, RoutedEventArgs e)
    {
        if (_load is not { IsValid: true } || _presetService is null || _deviceProvider is null)
        {
            return;
        }

        StopCaptureCore();
        if (!CheckGameClosedBeforePreset() || !ConfirmPresetWithoutPending("salvo"))
        {
            return;
        }

        Window? owner = Window.GetWindow(this);
        bool hasGlobalConfig = _homeDirectory is not null && File.Exists(Path.Combine(_homeDirectory, "config.cfg"));
        var dialog = new SavePresetWindow(_load.Profile, hasGlobalConfig) { Owner = owner };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        DeviceScanResult scan = _deviceProvider.Scan();
        _devices = scan.Devices;
        _deviceError = scan.Error;

        try
        {
            SavePresetResult result = _presetService.SaveFromProfile(_load.Profile, dialog.PresetName, dialog.IncludeDrivingSettings, _devices);
            ControlPreset preset = result.Preset;
            DataChanged?.Invoke(_selectedKey, null, preset.Id);

            string message = $"Preset \"{preset.Name}\" salvo: controls.sii v{preset.ControlsVersion} ({preset.ControlsLineCount} linhas), " +
                             $"{preset.LocalSettings.Count} chaves de câmbio/pedais/direção" +
                             (preset.DrivingSettings.Count > 0 ? $" e {preset.DrivingSettings.Count} ajustes de condução." : ".");
            string body = result.Warnings.Count > 0
                ? "Avisos:\n- " + string.Join("\n- ", result.Warnings)
                : "O preset guarda o controls.sii atual do perfil, já com os botões/POVs e eixos aplicados. Use-o para configurar perfis novos na aba Controles.";
            MessageDialog.Info(Window.GetWindow(this), "Preset salvo", message, body);
        }
        catch (GameRunningException)
        {
            _gameRunning = true;
            ShowGameRunningDialog();
            DataChanged?.Invoke(_selectedKey, null, null);
        }
        catch (Exception ex) when (ex is PresetValidationException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            MessageDialog.Error(Window.GetWindow(this), "Não foi possível salvar o preset", ex.Message);
            RenderAll();
        }
    }

    private void UpdatePreset_Click(object sender, RoutedEventArgs e)
    {
        if (_load is not { IsValid: true } || _presetService is null || _deviceProvider is null)
        {
            return;
        }

        StopCaptureCore();
        if (!CheckGameClosedBeforePreset() || !ConfirmPresetWithoutPending("atualizado"))
        {
            return;
        }

        if (_presets.Count == 0)
        {
            MessageDialog.Info(
                Window.GetWindow(this),
                "Nenhum preset salvo",
                "Ainda não existe preset para atualizar.",
                "Use \"Salvar como novo preset\" para criar o primeiro com o controls.sii deste perfil.");
            return;
        }

        Window? owner = Window.GetWindow(this);
        bool hasGlobalConfig = _homeDirectory is not null && File.Exists(Path.Combine(_homeDirectory, "config.cfg"));
        var dialog = new UpdatePresetWindow(_presets, _load.Profile, hasGlobalConfig) { Owner = owner };
        if (dialog.ShowDialog() != true || dialog.SelectedPreset is null)
        {
            return;
        }

        ControlPreset selected = dialog.SelectedPreset;
        DeviceScanResult scan = _deviceProvider.Scan();
        _devices = scan.Devices;
        _deviceError = scan.Error;

        try
        {
            SavePresetResult result = _presetService.UpdateFromProfile(selected, _load.Profile, dialog.IncludeDrivingSettings, _devices);
            ControlPreset updated = result.Preset;
            DataChanged?.Invoke(_selectedKey, null, updated.Id);

            string message = $"O preset \"{updated.Name}\" agora usa o controls.sii atual do perfil \"{_load.Profile.Name}\": " +
                             $"v{updated.ControlsVersion} ({updated.ControlsLineCount} linhas).";
            var body = new List<string>
            {
                "As próximas aplicações deste preset em perfis novos já incluem estes botões/POVs e eixos.",
            };
            if (result.Warnings.Count > 0)
            {
                body.Add(string.Empty);
                body.Add("Avisos:");
                body.AddRange(result.Warnings.Select(w => $"• {w}"));
            }

            MessageDialog.Info(Window.GetWindow(this), "Preset atualizado", message, string.Join("\n", body));
        }
        catch (GameRunningException)
        {
            _gameRunning = true;
            ShowGameRunningDialog();
            DataChanged?.Invoke(_selectedKey, null, null);
        }
        catch (Exception ex) when (ex is PresetValidationException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            MessageDialog.Error(Window.GetWindow(this), "Não foi possível atualizar o preset", ex.Message);
            RenderAll();
        }
    }
}
