using System.Text;
using Ets2ControlKeeper.Core.Models;
using Ets2ControlKeeper.Core.Sii;
using Ets2ControlKeeper.Core.Utilities;

namespace Ets2ControlKeeper.Core.Mapping;

/// <summary>
/// Calcula o que o mapeador vai alterar no controls.sii de um perfil, sem gravar nada.
/// Somente tokens físicos de joystick nas linhas "mix &lt;ação&gt;" simples e o eixo das linhas
/// "input &lt;função&gt;" são alterados; termos lógicos, expressões mix, constantes, estrutura,
/// versão e demais linhas ficam intactos (exceto GUIDs de instância de dispositivos que mudaram
/// de porta USB, com o mesmo critério da aplicação de presets).
/// </summary>
public sealed class ControlsEditPlanner
{
    public ProfileControlsLoad LoadProfile(Ets2Profile profile)
    {
        string directory = Path.GetFullPath(profile.DirectoryPath);
        if (!Directory.Exists(directory))
        {
            return new ProfileControlsLoad(profile, null, null, null, $"A pasta do perfil '{profile.Name}' não existe mais.");
        }

        string controlsPath = Path.Combine(directory, "controls.sii");
        if (!File.Exists(controlsPath))
        {
            return new ProfileControlsLoad(
                profile,
                null,
                null,
                null,
                $"O perfil '{profile.Name}' ainda não tem controls.sii. Entre no perfil e abra Opções → Controles uma vez para o jogo criar o arquivo.");
        }

        try
        {
            string hash = TextFile.TryComputeSha256(controlsPath) ?? string.Empty;
            string text = TextFile.ReadText(controlsPath);
            ControlsDocument document = ControlsParser.Parse(text);
            return new ProfileControlsLoad(profile, text, hash, document, null);
        }
        catch (ControlsFormatException ex)
        {
            return new ProfileControlsLoad(profile, null, null, null, $"O controls.sii do perfil '{profile.Name}' está inválido: {ex.Message}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            return new ProfileControlsLoad(profile, null, null, null, $"Não foi possível ler o controls.sii de '{profile.Name}': {ex.Message}");
        }
    }

    /// <summary>Situação dos dispositivos declarados no controls.sii em relação aos dispositivos conectados.</summary>
    public IReadOnlyList<DeviceRemapStatus> DescribeDevices(ControlsDocument document, IReadOnlyList<InputDeviceInfo> currentDevices) =>
        ControlsRemapper.Remap(document, currentDevices ?? Array.Empty<InputDeviceInfo>()).Devices;

    public ControlsEditPlan BuildPlan(
        Ets2Profile target,
        string? expectedSourceHash,
        IReadOnlyList<BindingEdit> edits,
        IReadOnlyList<InputDeviceInfo> currentDevices,
        bool gameRunning,
        string? deviceScanError = null,
        IReadOnlyList<AxisEdit>? axisEdits = null)
    {
        string targetDirectory = Path.GetFullPath(target.DirectoryPath);
        if (!Directory.Exists(targetDirectory))
        {
            throw new MappingValidationException($"A pasta do perfil '{target.Name}' não existe mais.");
        }

        string controlsPath = Path.Combine(targetDirectory, "controls.sii");
        if (!File.Exists(controlsPath))
        {
            throw new MappingValidationException(
                $"O perfil '{target.Name}' ainda não tem controls.sii. Entre no perfil e abra Opções → Controles uma vez para o jogo criar o arquivo.");
        }

        string originalText;
        string currentHash;
        try
        {
            currentHash = TextFile.TryComputeSha256(controlsPath) ?? string.Empty;
            originalText = TextFile.ReadText(controlsPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            throw new MappingValidationException($"Não foi possível ler o controls.sii de '{target.Name}': {ex.Message}");
        }

        if (!string.IsNullOrWhiteSpace(expectedSourceHash)
            && !string.Equals(expectedSourceHash, currentHash, StringComparison.OrdinalIgnoreCase))
        {
            throw new ApplyConflictException(
                "O controls.sii do perfil mudou desde que foi carregado no mapeador (o jogo ou outro programa pode ter alterado o arquivo). Confira a lista recarregada e tente novamente.");
        }

        ControlsDocument document;
        try
        {
            document = ControlsParser.Parse(originalText);
        }
        catch (ControlsFormatException ex)
        {
            throw new MappingValidationException($"O controls.sii do perfil '{target.Name}' está inválido: {ex.Message}");
        }

        var warnings = new List<string>();
        if (!string.IsNullOrWhiteSpace(deviceScanError))
        {
            warnings.Add($"Não foi possível consultar os dispositivos DirectInput ({deviceScanError}). Os GUIDs do arquivo foram mantidos; os botões capturados podem não funcionar até o dispositivo ser reconectado.");
        }

        ControlsRemapResult remap = ControlsRemapper.Remap(document, currentDevices ?? Array.Empty<InputDeviceInfo>());
        if (string.IsNullOrWhiteSpace(deviceScanError))
        {
            foreach (DeviceRemapStatus status in remap.Devices)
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

        ControlsDocument remapped = string.Equals(remap.Text, originalText, StringComparison.Ordinal)
            ? document
            : ControlsParser.Parse(remap.Text);

        var replacements = new Dictionary<string, string>(StringComparer.Ordinal);
        var changes = new List<BindingChange>();
        var axisChanges = new List<AxisChange>();
        var seenActions = new HashSet<string>(StringComparer.Ordinal);
        var seenInputs = new HashSet<string>(StringComparer.Ordinal);

        foreach (BindingEdit edit in edits ?? Array.Empty<BindingEdit>())
        {
            string action = (edit.Action ?? string.Empty).Trim();
            if (action.Length == 0)
            {
                throw new MappingValidationException("Ação vazia na lista de alterações do mapeador.");
            }

            if (!seenActions.Add(action))
            {
                throw new MappingValidationException($"A ação '{action}' foi incluída mais de uma vez nas alterações.");
            }

            ControlsLine line = remapped.Find("mix", action)
                ?? throw new MappingValidationException($"A ação '{MappingCatalog.DisplayName(action)}' não existe no controls.sii deste perfil.");

            string oldExpression = line.Expression;
            BindingExpressionInfo info = BindingExpression.Analyze(oldExpression);
            if (!info.IsEditable)
            {
                throw new MappingValidationException(
                    $"A ação '{MappingCatalog.DisplayName(action)}' usa uma expressão composta e não pode ser editada pelo mapeador. Nenhum arquivo foi alterado.");
            }

            if (edit.Token is not null && !edit.Token.IsBindable)
            {
                throw new MappingValidationException("O mapeador só vincula botões e POVs; eixos analógicos não são capturados.");
            }

            string newExpression = BindingExpression.SetPhysicalToken(oldExpression, edit.Token);
            bool changed = !string.Equals(oldExpression, newExpression, StringComparison.Ordinal);
            if (changed)
            {
                replacements[line.LogicalKey] = ControlsParser.BuildContent("mix", action, $"`{newExpression}`");
            }

            changes.Add(new BindingChange(
                action,
                MappingCatalog.GetLabel(action) ?? action,
                oldExpression,
                newExpression,
                info.PhysicalTokens,
                edit.Token,
                changed));
        }

        foreach (AxisEdit edit in axisEdits ?? Array.Empty<AxisEdit>())
        {
            string inputName = (edit.Input ?? string.Empty).Trim();
            if (inputName.Length == 0)
            {
                throw new MappingValidationException("Função de eixo vazia na lista de alterações do mapeador.");
            }

            if (!seenInputs.Add(inputName))
            {
                throw new MappingValidationException($"A função de eixo '{inputName}' foi incluída mais de uma vez nas alterações.");
            }

            ControlsLine line = remapped.Find("input", inputName)
                ?? throw new MappingValidationException($"A função de eixo '{MappingAxisCatalog.DisplayName(inputName)}' não existe no controls.sii deste perfil.");

            string oldExpression = line.Expression;
            if (!AxisBinding.TryParseToken(oldExpression, out PhysicalToken? oldToken))
            {
                throw new MappingValidationException(
                    $"A linha input de '{MappingAxisCatalog.DisplayName(inputName)}' usa uma expressão composta ou desconhecida e não pode ser editada pelo mapeador. Nenhum arquivo foi alterado.");
            }

            if (edit.Token is not null && edit.Token.Kind != PhysicalTokenKind.Axis)
            {
                throw new MappingValidationException("Linhas input só aceitam eixos analógicos; botões e POVs são vinculados a ações mix.");
            }

            string newExpression = AxisBinding.SetToken(oldExpression, edit.Token);
            bool changed = !string.Equals(oldExpression, newExpression, StringComparison.Ordinal);
            if (changed)
            {
                replacements[line.LogicalKey] = ControlsParser.BuildContent("input", inputName, $"`{newExpression}`");
            }

            axisChanges.Add(new AxisChange(
                inputName,
                MappingAxisCatalog.GetLabel(inputName) ?? inputName,
                oldExpression,
                newExpression,
                oldToken,
                edit.Token,
                changed));
        }

        string newText = replacements.Count == 0 ? remap.Text : remapped.RenderWithReplacements(replacements);
        ControlsDocument validated;
        try
        {
            validated = ControlsParser.Parse(newText);
        }
        catch (ControlsFormatException ex)
        {
            throw new InvalidOperationException($"O controls.sii gerado pelo mapeador ficou inválido: {ex.Message}", ex);
        }

        VerifyStructure(document, remapped, validated, changes, axisChanges);
        AddDuplicateWarnings(validated, changes, warnings);
        AddAxisDuplicateWarnings(validated, axisChanges, warnings);

        bool willWrite = !string.Equals(newText, originalText, StringComparison.Ordinal);

        return new ControlsEditPlan
        {
            Target = target,
            NewControlsText = newText,
            ResultingControlsVersion = document.Version,
            Changes = changes,
            AxisChanges = axisChanges,
            Remap = remap,
            Warnings = warnings,
            SourceHash = currentHash,
            GameRunningAtPreview = gameRunning,
            ControlsWillBeWritten = willWrite,
        };
    }

    private static void VerifyStructure(
        ControlsDocument original,
        ControlsDocument remapped,
        ControlsDocument edited,
        IReadOnlyList<BindingChange> changes,
        IReadOnlyList<AxisChange> axisChanges)
    {
        if (edited.Version != original.Version
            || edited.Lines.Count != original.Lines.Count
            || edited.DeclaredLineCount != original.DeclaredLineCount)
        {
            throw new InvalidOperationException("A edição alterou a estrutura do controls.sii.");
        }

        var allowedChanges = new HashSet<string>(
            changes.Where(c => c.Changed).Select(c => $"mix:{c.Action}").Concat(axisChanges.Where(c => c.Changed).Select(c => $"input:{c.InputName}")),
            StringComparer.Ordinal);

        foreach (ControlsLine line in original.Lines)
        {
            if (!string.Equals(line.Content, remapped.ByKey[line.LogicalKey].Content, StringComparison.Ordinal))
            {
                allowedChanges.Add(line.LogicalKey);
            }
        }

        foreach (ControlsLine line in original.Lines)
        {
            if (allowedChanges.Contains(line.LogicalKey))
            {
                continue;
            }

            if (!string.Equals(line.Content, edited.ByKey[line.LogicalKey].Content, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"A edição alterou uma linha que não deveria mudar: {line.LogicalKey}.");
            }
        }

        foreach (BindingChange change in changes.Where(c => c.Changed))
        {
            ControlsLine line = edited.Find("mix", change.Action)
                ?? throw new InvalidOperationException($"A ação '{change.Action}' desapareceu do controls.sii editado.");
            if (!string.Equals(line.Expression, change.NewExpression, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"A expressão gerada para '{change.Action}' não confere.");
            }

            BindingExpressionInfo before = BindingExpression.Analyze(change.OldExpression);
            BindingExpressionInfo after = BindingExpression.Analyze(change.NewExpression);
            if (!before.IsEditable || !after.IsEditable)
            {
                throw new InvalidOperationException($"A ação '{change.Action}' deixou de ser editável.");
            }

            List<string> beforeLogical = before.Terms.Where(t => !t.IsPhysical).Select(t => t.Text).ToList();
            List<string> afterLogical = after.Terms.Where(t => !t.IsPhysical).Select(t => t.Text).ToList();
            if (!beforeLogical.SequenceEqual(afterLogical, StringComparer.Ordinal))
            {
                throw new InvalidOperationException($"Termos de teclado, mouse, interface ou semantical foram alterados em '{change.Action}'.");
            }

            if (change.NewToken is null)
            {
                if (after.PhysicalTokens.Count != 0)
                {
                    throw new InvalidOperationException($"A ação '{change.Action}' ainda contém tokens físicos após a limpeza.");
                }
            }
            else if (after.PhysicalTokens.Count != 1 || after.PhysicalTokens[0] != change.NewToken)
            {
                throw new InvalidOperationException($"A ação '{change.Action}' não ficou com o token físico esperado.");
            }
        }

        foreach (AxisChange change in axisChanges.Where(c => c.Changed))
        {
            ControlsLine line = edited.Find("input", change.InputName)
                ?? throw new InvalidOperationException($"A função de eixo '{change.InputName}' desapareceu do controls.sii editado.");
            if (!string.Equals(line.Expression, change.NewExpression, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"A linha input gerada para '{change.InputName}' não confere.");
            }

            if (!AxisBinding.TryParseToken(change.NewExpression, out PhysicalToken? after) || after != change.NewToken)
            {
                throw new InvalidOperationException($"A função de eixo '{change.InputName}' não ficou com o eixo esperado.");
            }
        }
    }

    private static void AddAxisDuplicateWarnings(ControlsDocument document, IReadOnlyList<AxisChange> axisChanges, List<string> warnings)
    {
        var warned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (AxisChange change in axisChanges.Where(c => c.Changed && c.NewToken is not null))
        {
            PhysicalToken token = change.NewToken!;
            if (!warned.Add(token.Binding))
            {
                continue;
            }

            var users = new List<string>();
            foreach (ControlsLine line in document.Lines)
            {
                if (line.Kind == "input"
                    && AxisBinding.TryParseToken(line.Expression, out PhysicalToken? axis)
                    && axis == token)
                {
                    users.Add(MappingAxisCatalog.DisplayName(line.Name));
                }
                else if (line.Kind == "mix" && BindingExpression.FindJoystickTokens(line.Expression).Contains(token))
                {
                    users.Add(MappingCatalog.DisplayName(line.Name));
                }
            }

            if (users.Count > 1)
            {
                warnings.Add(
                    $"O {token.DisplayWithSlot} ficou vinculado a mais de uma função: {string.Join(", ", users)}. O ETS2 vai usar o mesmo eixo em todas elas.");
            }
        }
    }

    private static void AddDuplicateWarnings(ControlsDocument document, IReadOnlyList<BindingChange> changes, List<string> warnings)
    {
        var warned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (BindingChange change in changes.Where(c => c.Changed && c.NewToken is not null))
        {
            PhysicalToken token = change.NewToken!;
            if (!warned.Add(token.Binding))
            {
                continue;
            }

            var users = new List<string>();
            foreach (ControlsLine line in document.Lines)
            {
                if (line.Kind == "mix" && BindingExpression.FindJoystickTokens(line.Expression).Contains(token))
                {
                    users.Add(MappingCatalog.DisplayName(line.Name));
                }
            }

            if (users.Count > 1)
            {
                warnings.Add(
                    $"O {token.DisplayWithSlot} ficou vinculado a mais de uma ação: {string.Join(", ", users)}. O ETS2 vai acionar todas elas com o mesmo botão.");
            }
        }
    }
}
