using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Ets2ControlKeeper.App.Presentation;
using Ets2ControlKeeper.Core.Models;

namespace Ets2ControlKeeper.App.Views;

/// <summary>Escolhe qual preset existente receberá o controls.sii atual do perfil (depois de mapear botões).</summary>
public partial class UpdatePresetWindow : Window
{
    private readonly bool _hasGlobalConfig;
    private readonly List<PresetRow> _rows;
    private bool _rendering;

    public UpdatePresetWindow(IReadOnlyList<ControlPreset> presets, Ets2Profile profile, bool hasGlobalConfig)
    {
        InitializeComponent();
        _hasGlobalConfig = hasGlobalConfig;
        SubtitleText.Text = $"Substituir o controls.sii do preset pelo estado atual do perfil \"{profile.Name}\" ({profile.KindLabel}).";

        _rows = presets.Select(p => new PresetRow(p)).ToList();
        _rendering = true;
        PresetList.ItemsSource = _rows;
        PresetList.SelectedItem = _rows.FirstOrDefault();
        _rendering = false;

        bool hasDriving = SelectedPreset?.DrivingSettings.Count > 0;
        IncludeDrivingCheck.IsChecked = hasDriving;
        IncludeDrivingCheck.IsEnabled = hasGlobalConfig;
        UpdateHint();

        SummaryText.Text = string.Join("\n", new[]
        {
            "• controls.sii completo deste perfil (já com os botões/POVs que você acabou de mapear).",
            "• Câmbio, pedais e direção do config_local.cfg do perfil.",
            "• Nome, ID e data de criação do preset não mudam; só o conteúdo e a data de atualização.",
            "• As próximas aplicações deste preset em perfis novos já usam os botões novos.",
        });
    }

    public ControlPreset? SelectedPreset => (PresetList.SelectedItem as PresetRow)?.Preset;

    /// <summary>Quando o config.cfg não existe, a caixa fica marcada e desabilitada se o preset já tinha ajustes: o serviço os mantém.</summary>
    public bool IncludeDrivingSettings => IncludeDrivingCheck.IsChecked == true;

    private void PresetList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_rendering || ErrorText is null)
        {
            return;
        }

        ErrorText.Visibility = Visibility.Collapsed;
        ControlPreset? preset = SelectedPreset;
        if (preset is null)
        {
            return;
        }

        bool hasDriving = preset.DrivingSettings.Count > 0;
        IncludeDrivingCheck.IsEnabled = _hasGlobalConfig;
        IncludeDrivingCheck.IsChecked = hasDriving;
        UpdateHint();
    }

    private void UpdateHint()
    {
        bool hasDriving = SelectedPreset?.DrivingSettings.Count > 0;
        if (!_hasGlobalConfig)
        {
            DrivingHint.Text = hasDriving
                ? "config.cfg não encontrado na pasta do jogo — os ajustes de condução que este preset já tem serão mantidos (e um aviso será mostrado)."
                : "config.cfg não encontrado na pasta do jogo — os ajustes de condução ficam indisponíveis.";
        }
        else if (hasDriving)
        {
            DrivingHint.Text = "Marcado: mantém os ajustes de condução atuais do config.cfg. Desmarcado: o preset passa a ter só os controles (os ajustes de condução são removidos do preset).";
        }
        else
        {
            DrivingHint.Text = "Opcional: este preset não tem ajustes de condução. Marque para incluir os ajustes atuais do config.cfg (ABS, anti-slip, solavancos, cabos do reboque, transmissão inteligente, faróis automáticos, sensor de chuva e reset da suspensão).";
        }
    }

    private void Update_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedPreset is null)
        {
            ErrorText.Text = "Selecione um preset na lista para atualizar.";
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
            e.Handled = true;
        }
    }
}
