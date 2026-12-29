using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Ets2ControlKeeper.App.Presentation;
using Ets2ControlKeeper.Core.Config;
using Ets2ControlKeeper.Core.Models;
using Ets2ControlKeeper.Core.Services;

namespace Ets2ControlKeeper.App.Views;

public partial class PreviewWindow : Window
{
    private readonly Func<bool, ApplyPlan> _replan;
    private readonly Func<ApplyPlan, ApplyResult> _apply;
    private ApplyPlan _plan;
    private bool _rendering;

    public PreviewWindow(ApplyPlan initialPlan, Func<bool, ApplyPlan> replan, Func<ApplyPlan, ApplyResult> apply)
    {
        InitializeComponent();
        _plan = initialPlan;
        _replan = replan;
        _apply = apply;
        Height = Math.Min(800, Math.Max(520, SystemParameters.WorkArea.Height - 40));

        _rendering = true;
        IncludeDrivingCheck.IsChecked = initialPlan.IncludeDrivingSettings;
        _rendering = false;
        Render();
    }

    public ApplyResult? Result { get; private set; }

    public Exception? Failure { get; private set; }

    private void Render()
    {
        ApplyPlan plan = _plan;
        SubtitleText.Text = $"Preset \"{plan.Preset.Name}\" → perfil \"{plan.Target.Name}\" ({plan.Target.KindLabel})";
        GameBanner.Visibility = plan.GameRunningAtPreview ? Visibility.Visible : Visibility.Collapsed;
        StrategyText.Text = plan.StrategyLabel;
        ControlsSummaryText.Text = plan.ControlsSummary;

        RemapItems.ItemsSource = plan.Devices.Select(RemapRows.Build).ToList();
        FilesItems.ItemsSource = plan.Files.Select(f => new FileRow
        {
            Title = $"{f.Scope} · {f.FileName}",
            Summary = f.Summary,
            Pill = f.WillWrite ? "Será gravado" : "Sem alterações",
            PillForeground = f.WillWrite ? Palette.Accent : Palette.TextMuted,
            PillBackground = f.WillWrite ? Palette.AccentSoft : Palette.SurfaceHover,
        }).ToList();

        LocalSection.Visibility = plan.Preset.LocalSettings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        List<ChangeRow> localChanges = BuildChangeRows(plan.ChangedLocalKeys);
        LocalChangesItems.ItemsSource = localChanges;
        LocalChangesItems.Visibility = localChanges.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        LocalNoChanges.Visibility = localChanges.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        bool hasDriving = plan.Preset.DrivingSettings.Count > 0;
        DrivingSection.Visibility = hasDriving ? Visibility.Visible : Visibility.Collapsed;
        if (hasDriving)
        {
            _rendering = true;
            IncludeDrivingCheck.IsChecked = plan.IncludeDrivingSettings;
            _rendering = false;

            List<ChangeRow> drivingChanges = BuildChangeRows(plan.ChangedDrivingKeys);
            DrivingChangesItems.ItemsSource = drivingChanges;
            DrivingChangesItems.Visibility = drivingChanges.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            DrivingNoChanges.Visibility = drivingChanges.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            DrivingNoChanges.Text = !plan.IncludeDrivingSettings
                ? "Ajustes de condução não serão aplicados (opção desmarcada)."
                : plan.Warnings.Any(w => w.Contains("config.cfg", StringComparison.Ordinal))
                    ? "config.cfg não pôde ser lido ou não foi encontrado; os ajustes de condução não serão aplicados."
                    : "Já está igual ao preset.";
        }

        WarningItems.ItemsSource = plan.Warnings.ToList();
        WarningsSection.Visibility = plan.Warnings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        ApplyButton.IsEnabled = plan.HasChanges && !plan.GameRunningAtPreview;
        ApplyButton.Content = !plan.HasChanges ? "Nada a alterar" : "Aplicar preset";
    }

    private static List<ChangeRow> BuildChangeRows(IEnumerable<KeyChange> changes) =>
        changes
            .Where(c => c.Changed)
            .Select(c => new ChangeRow
            {
                Label = c.Label,
                Key = c.Key,
                OldValue = ConfigKeys.FormatDisplayValue(c.Key, c.OldValue),
                NewValue = ConfigKeys.FormatDisplayValue(c.Key, c.NewValue),
            })
            .ToList();

    private void IncludeDriving_Changed(object sender, RoutedEventArgs e)
    {
        if (_rendering)
        {
            return;
        }

        bool include = IncludeDrivingCheck.IsChecked == true;
        try
        {
            _plan = _replan(include);
            Render();
        }
        catch (Exception ex)
        {
            Failure = ex;
            DialogResult = false;
        }
    }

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
                _plan = _replan(_plan.IncludeDrivingSettings);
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
