using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Ets2ControlKeeper.Core.Models;

namespace Ets2ControlKeeper.App.Views;

public partial class SavePresetWindow : Window
{
    public SavePresetWindow(Ets2Profile profile, bool hasGlobalConfig)
    {
        InitializeComponent();

        SourceText.Text = $"Perfil de origem: {profile.Name} ({profile.KindLabel}) — {profile.ControlsStatusLabel}";
        IncludeDrivingCheck.IsChecked = hasGlobalConfig;
        IncludeDrivingCheck.IsEnabled = hasGlobalConfig;
        if (!hasGlobalConfig)
        {
            DrivingHint.Text = "config.cfg não encontrado na pasta do jogo — os ajustes de condução ficam indisponíveis.";
        }

        var parts = new List<string>
        {
            $"• controls.sii completo — versão {profile.ControlsVersion}, {profile.ControlsLineCount} linhas (dispositivos, eixos, botões e constantes).",
        };
        if (profile.HasConfigLocal)
        {
            parts.Add("• Câmbio, pedais e direção do config_local.cfg: tipo de câmbio, layout do câmbio H, ângulo do volante, retorno automático, embreagem, freio e chaves relacionadas.");
        }
        else
        {
            parts.Add("• O perfil não tem config_local.cfg: apenas o controls.sii será guardado.");
        }

        if (hasGlobalConfig)
        {
            parts.Add("• Se marcado acima: apenas os ajustes de condução do config.cfg global.");
        }

        SummaryText.Text = string.Join("\n", parts);
        NameBox.Text = $"Preset — {profile.Name}";
        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    public string PresetName { get; private set; } = string.Empty;

    public bool IncludeDrivingSettings { get; private set; }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        string name = NameBox.Text.Trim();
        if (name.Length == 0)
        {
            ShowError("Digite um nome para o preset.");
            return;
        }

        if (name.Length > 100)
        {
            ShowError("O nome do preset deve ter no máximo 100 caracteres.");
            return;
        }

        if (name.Any(char.IsControl))
        {
            ShowError("O nome do preset contém caracteres inválidos.");
            return;
        }

        PresetName = name;
        IncludeDrivingSettings = IncludeDrivingCheck.IsEnabled && IncludeDrivingCheck.IsChecked == true;
        DialogResult = true;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
        NameBox.Focus();
    }

    private void NameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (ErrorText is not null)
        {
            ErrorText.Visibility = Visibility.Collapsed;
        }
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
