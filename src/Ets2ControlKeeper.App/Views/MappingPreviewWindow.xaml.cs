using System.Windows;
using System.Windows.Input;
using Ets2ControlKeeper.App.Presentation;
using Ets2ControlKeeper.Core.Mapping;
using Ets2ControlKeeper.Core.Models;

namespace Ets2ControlKeeper.App.Views;

/// <summary>Prévia modal do mapeamento: mostra bindings, GUIDs e avisos antes de gravar o controls.sii.</summary>
public partial class MappingPreviewWindow : Window
{
    private readonly Func<ControlsEditPlan> _replan;
    private readonly Func<ControlsEditPlan, ControlsEditResult> _apply;
    private ControlsEditPlan _plan;

    public MappingPreviewWindow(ControlsEditPlan initialPlan, Func<ControlsEditPlan> replan, Func<ControlsEditPlan, ControlsEditResult> apply)
    {
        InitializeComponent();
        _plan = initialPlan;
        _replan = replan;
        _apply = apply;
        Height = Math.Min(Height, Math.Max(520, SystemParameters.WorkArea.Height - 40));
        Render();
    }

    public ControlsEditResult? Result { get; private set; }

    public Exception? Failure { get; private set; }

    private void Render()
    {
        ControlsEditPlan plan = _plan;
        SubtitleText.Text = $"Perfil \"{plan.Target.Name}\" ({plan.Target.KindLabel}) — controls.sii v{plan.ResultingControlsVersion}";
        GameBanner.Visibility = plan.GameRunningAtPreview ? Visibility.Visible : Visibility.Collapsed;
        SummaryText.Text = plan.Summary;

        var rows = new List<MappingChangeRow>();
        foreach (BindingChange change in plan.ChangedBindings)
        {
            rows.Add(BuildChangeRow(
                change.Label,
                change.Action,
                change.OldExpression,
                change.NewExpression,
                removing: change.NewToken is null,
                adding: change.OldTokens.Count == 0));
        }

        foreach (AxisChange change in plan.ChangedAxisBindings)
        {
            rows.Add(BuildChangeRow(
                $"{change.Label} (eixo)",
                change.InputName,
                change.OldExpression,
                change.NewExpression,
                removing: change.NewToken is null,
                adding: change.OldToken is null));
        }

        BindingsItems.ItemsSource = rows;
        BindingsItems.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        BindingsEmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        RemapItems.ItemsSource = plan.Devices.Select(RemapRows.Build).ToList();

        WarningItems.ItemsSource = plan.Warnings.ToList();
        WarningsSection.Visibility = plan.Warnings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        ApplyButton.IsEnabled = plan.HasChanges && !plan.GameRunningAtPreview;
        ApplyButton.Content = !plan.HasChanges ? "Nada a alterar" : "Aplicar mudanças";
    }

    private static MappingChangeRow BuildChangeRow(
        string title,
        string actionName,
        string oldExpression,
        string newExpression,
        bool removing,
        bool adding)
    {
        string badge;
        System.Windows.Media.Brush foreground;
        System.Windows.Media.Brush background;
        if (removing)
        {
            badge = "Remover";
            foreground = Palette.Warning;
            background = Palette.WarningSoft;
        }
        else if (adding)
        {
            badge = "Adicionar";
            foreground = Palette.Success;
            background = Palette.SuccessSoft;
        }
        else
        {
            badge = "Trocar";
            foreground = Palette.Accent;
            background = Palette.AccentSoft;
        }

        return new MappingChangeRow(
            title,
            actionName,
            $"Antes:  {FormatExpression(oldExpression)}",
            $"Depois: {FormatExpression(newExpression)}",
            badge,
            foreground,
            background);
    }

    private static string FormatExpression(string expression) =>
        string.IsNullOrEmpty(expression) ? "(vazia)" : expression;

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (!_plan.HasChanges || _plan.GameRunningAtPreview)
        {
            return;
        }

        try
        {
            Result = _apply(_plan);
            DialogResult = true;
        }
        catch (GameRunningException)
        {
            // O jogo abriu entre a prévia e o clique: recalcula o plano e mantém a janela aberta.
            try
            {
                _plan = _replan();
                Render();
            }
            catch (Exception ex)
            {
                Failure = ex;
                DialogResult = false;
            }
        }
        catch (Exception ex)
        {
            Failure = ex;
            DialogResult = false;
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
}
