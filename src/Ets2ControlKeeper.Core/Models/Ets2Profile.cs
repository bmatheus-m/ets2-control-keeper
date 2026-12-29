namespace Ets2ControlKeeper.Core.Models;

public enum Ets2ProfileKind
{
    Local,
    SteamCloud,
}

/// <summary>Perfil encontrado na pasta local do ETS2 (nunca inclui saves do Steam Cloud).</summary>
public sealed record Ets2Profile(
    string Id,
    string Name,
    Ets2ProfileKind Kind,
    string DirectoryPath,
    string HomePath,
    bool HasControlsFile,
    bool ControlsValid,
    int? ControlsVersion,
    int? ControlsLineCount,
    bool HasConfigLocal,
    DateTime? LastWriteTimeUtc)
{
    public string KindLabel => Kind == Ets2ProfileKind.SteamCloud ? "Steam Cloud" : "Local";

    public string ControlsStatusLabel
    {
        get
        {
            if (!HasControlsFile)
            {
                return "sem controls.sii";
            }

            return ControlsValid
                ? $"controles v{ControlsVersion} · {ControlsLineCount} linhas"
                : "controls.sii inválido";
        }
    }
}
