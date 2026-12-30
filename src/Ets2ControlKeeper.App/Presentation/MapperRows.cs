using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows.Media;
using Ets2ControlKeeper.Core.Mapping;

namespace Ets2ControlKeeper.App.Presentation;

/// <summary>Busca sem diferenciar maiúsculas nem acentos (ex.: "ignicao" encontra "ignição").</summary>
internal static class SearchText
{
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        foreach (char c in text.Normalize(NormalizationForm.FormKD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(char.ToLowerInvariant(c));
            }
        }

        return builder.ToString();
    }

    public static string[] Terms(string? query) =>
        Normalize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

/// <summary>
/// Linha da lista do mapeador (ação de botão/POV ou eixo analógico); atualizada no lugar
/// (sem recriar a lista) quando um vínculo muda.
/// </summary>
internal sealed class MapperActionRow : INotifyPropertyChanged
{
    private string _bindingLine = string.Empty;
    private Brush _bindingForeground = Palette.TextMuted;
    private string _badgeText = string.Empty;
    private Brush _badgeForeground = Palette.TextMuted;
    private Brush _badgeBackground = Palette.SurfaceHover;
    private string _tooltip = string.Empty;

    private MapperActionRow(MappingActionBinding? binding, MappingAxisBinding? axisBinding)
    {
        Binding = binding;
        AxisBinding = axisBinding;
        string label = Label;
        string name = ActionName;
        string category = Category;
        string hint = Hint;
        NormalizedSearchText = SearchText.Normalize($"{label} {name} {category} {hint}");
    }

    public static MapperActionRow FromAction(MappingActionBinding binding) => new(binding, null);

    public static MapperActionRow FromAxis(MappingAxisBinding axisBinding) => new(null, axisBinding);

    public MappingActionBinding? Binding { get; }

    public MappingAxisBinding? AxisBinding { get; }

    public bool IsAxis => AxisBinding is not null;

    public string ActionName => IsAxis ? AxisBinding!.Name : Binding!.Name;

    public string Label => IsAxis ? AxisBinding!.Label : Binding!.Label;

    public string Category => IsAxis ? AxisBinding!.Category : Binding!.Category;

    public string Hint => IsAxis ? AxisBinding!.Definition.Hint : Binding!.Definition.Hint;

    public bool IsEditable => IsAxis ? AxisBinding!.IsEditable : Binding!.Analysis.IsEditable;

    public bool IsFeatured => IsAxis ? AxisBinding!.Definition.Featured : Binding!.Definition.Featured;

    public string NormalizedSearchText { get; }

    public string BindingLine
    {
        get => _bindingLine;
        private set
        {
            if (!string.Equals(_bindingLine, value, StringComparison.Ordinal))
            {
                _bindingLine = value;
                OnPropertyChanged();
            }
        }
    }

    public Brush BindingForeground
    {
        get => _bindingForeground;
        private set
        {
            if (!ReferenceEquals(_bindingForeground, value))
            {
                _bindingForeground = value;
                OnPropertyChanged();
            }
        }
    }

    public string BadgeText
    {
        get => _badgeText;
        private set
        {
            if (!string.Equals(_badgeText, value, StringComparison.Ordinal))
            {
                _badgeText = value;
                OnPropertyChanged();
            }
        }
    }

    public Brush BadgeForeground
    {
        get => _badgeForeground;
        private set
        {
            if (!ReferenceEquals(_badgeForeground, value))
            {
                _badgeForeground = value;
                OnPropertyChanged();
            }
        }
    }

    public Brush BadgeBackground
    {
        get => _badgeBackground;
        private set
        {
            if (!ReferenceEquals(_badgeBackground, value))
            {
                _badgeBackground = value;
                OnPropertyChanged();
            }
        }
    }

    public string Tooltip
    {
        get => _tooltip;
        private set
        {
            if (!string.Equals(_tooltip, value, StringComparison.Ordinal))
            {
                _tooltip = value;
                OnPropertyChanged();
            }
        }
    }

    public bool Matches(IReadOnlyList<string> normalizedTerms)
    {
        foreach (string term in normalizedTerms)
        {
            if (!NormalizedSearchText.Contains(term, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    public void Update(
        string bindingLine,
        Brush bindingForeground,
        string badgeText,
        Brush badgeForeground,
        Brush badgeBackground,
        string tooltip)
    {
        BindingLine = bindingLine;
        BindingForeground = bindingForeground;
        BadgeText = badgeText;
        BadgeForeground = badgeForeground;
        BadgeBackground = badgeBackground;
        Tooltip = tooltip;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

internal sealed record MapperPendingRow(string ActionName, string Label, string ChangeText, Brush ChangeForeground);

/// <summary>Linha da prévia de mapeamento (antes → depois de cada binding).</summary>
internal sealed record MappingChangeRow(
    string Title,
    string ActionName,
    string OldExpression,
    string NewExpression,
    string Badge,
    Brush BadgeForeground,
    Brush BadgeBackground);
