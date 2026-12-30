using Ets2ControlKeeper.Core.Models;
using Ets2ControlKeeper.Core.Sii;

namespace Ets2ControlKeeper.Core.Mapping;

/// <summary>Pedido de edição: vincular um botão/POV (Token) ou limpar os botões físicos (Token = null).</summary>
public sealed record BindingEdit(string Action, PhysicalToken? Token);

/// <summary>Pedido de edição de eixo: vincular um eixo analógico à linha input (Token) ou deixá-la vazia (Token = null).</summary>
public sealed record AxisEdit(string Input, PhysicalToken? Token);

/// <summary>Resultado da edição de uma ação antes/depois.</summary>
public sealed record BindingChange(
    string Action,
    string Label,
    string OldExpression,
    string NewExpression,
    IReadOnlyList<PhysicalToken> OldTokens,
    PhysicalToken? NewToken,
    bool Changed)
{
    public string Summary
    {
        get
        {
            if (!Changed)
            {
                return "sem alteração";
            }

            if (NewToken is null)
            {
                return OldTokens.Count == 0 ? "sem botão" : $"remover {string.Join(", ", OldTokens.Select(t => t.DisplayLabel))}";
            }

            return OldTokens.Count == 0
                ? $"adicionar {NewToken.DisplayWithSlot}"
                : $"trocar {string.Join(", ", OldTokens.Select(t => t.DisplayLabel))} por {NewToken.DisplayWithSlot}";
        }
    }
}

/// <summary>Resultado da edição de uma linha input (eixo analógico) antes/depois.</summary>
public sealed record AxisChange(
    string InputName,
    string Label,
    string OldExpression,
    string NewExpression,
    PhysicalToken? OldToken,
    PhysicalToken? NewToken,
    bool Changed)
{
    public string Summary
    {
        get
        {
            if (!Changed)
            {
                return "sem alteração";
            }

            if (NewToken is null)
            {
                return OldToken is null ? "sem eixo" : $"remover {OldToken.DisplayWithSlot}";
            }

            return OldToken is null
                ? $"adicionar {NewToken.DisplayWithSlot}"
                : $"trocar {OldToken.DisplayWithSlot} por {NewToken.DisplayWithSlot}";
        }
    }
}

public sealed class ControlsEditPlan
{
    public required Ets2Profile Target { get; init; }

    public required string NewControlsText { get; init; }

    public required int ResultingControlsVersion { get; init; }

    /// <summary>Todas as edições pedidas em linhas mix (inclusive as que não mudaram nada).</summary>
    public required IReadOnlyList<BindingChange> Changes { get; init; }

    /// <summary>Todas as edições pedidas em linhas input (inclusive as que não mudaram nada).</summary>
    public IReadOnlyList<AxisChange> AxisChanges { get; init; } = Array.Empty<AxisChange>();

    public required ControlsRemapResult Remap { get; init; }

    public required IReadOnlyList<string> Warnings { get; init; }

    /// <summary>SHA-256 do controls.sii lido quando o plano foi montado; usado para detectar mudanças externas.</summary>
    public required string SourceHash { get; init; }

    public bool GameRunningAtPreview { get; init; }

    public bool ControlsWillBeWritten { get; init; }

    public bool HasChanges => ControlsWillBeWritten;

    public IEnumerable<BindingChange> ChangedBindings => Changes.Where(c => c.Changed);

    public IEnumerable<AxisChange> ChangedAxisBindings => AxisChanges.Where(c => c.Changed);

    public int ChangedAxisBindingsCount => AxisChanges.Count(c => c.Changed);

    /// <summary>Total de vínculos alterados, somando ações (mix) e eixos (input).</summary>
    public int ChangedBindingsCount => Changes.Count(c => c.Changed) + AxisChanges.Count(c => c.Changed);

    public IReadOnlyList<DeviceRemapStatus> Devices => Remap.Devices;

    public IEnumerable<DeviceRemapStatus> UpdatedGuids => Remap.Devices.Where(d => d.Status == RemapStatus.Updated);

    public string Summary
    {
        get
        {
            int bindings = ChangedBindingsCount;
            int guids = UpdatedGuids.Count();
            string text = bindings == 1
                ? $"1 vínculo alterado no controls.sii (v{ResultingControlsVersion})"
                : $"{bindings} vínculos alterados no controls.sii (v{ResultingControlsVersion})";
            if (guids > 0)
            {
                text += guids == 1 ? ", 1 GUID de dispositivo atualizado" : $", {guids} GUIDs de dispositivo atualizados";
            }

            return text;
        }
    }
}

public sealed record ControlsEditResult(
    bool Changed,
    ControlsEditPlan Plan,
    BackupManifest? Backup,
    IReadOnlyList<string> WrittenFiles);

/// <summary>Conteúdo do controls.sii de um perfil carregado para o mapeador (ou o motivo de não ter carregado).</summary>
public sealed record ProfileControlsLoad(
    Ets2Profile Profile,
    string? Text,
    string? Sha256,
    ControlsDocument? Document,
    string? Error)
{
    public bool IsValid => Document is not null && Text is not null && Sha256 is not null;
}

public sealed class MappingValidationException : Exception
{
    public MappingValidationException(string message) : base(message)
    {
    }
}
