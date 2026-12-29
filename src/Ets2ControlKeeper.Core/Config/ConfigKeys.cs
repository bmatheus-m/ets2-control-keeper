namespace Ets2ControlKeeper.Core.Config;

public static class ConfigKeys
{
    /// <summary>Chaves do config_local.cfg que definem câmbio, pedais, direção e configuração de entrada.</summary>
    public static readonly IReadOnlyList<string> LocalControlKeys =
    [
        "g_trans",
        "g_hshifter_layout",
        "g_hshifter_split",
        "g_hshifter_layout_shifting",
        "g_hshifter_synchronized",
        "g_steer_anim_range",
        "g_steer_autocenter",
        "g_pedal_clutch_range",
        "g_brake_intensity",
        "g_clutch_brake",
        "g_input_configured",
    ];

    /// <summary>Ajustes de condução opcionais do config.cfg (aids), sem tocar em gráficos, áudio ou interface.</summary>
    public static readonly IReadOnlyList<string> DrivingAidKeys =
    [
        "g_anti_slip",
        "g_abs",
        "g_bumps",
        "g_trailer_cables_mode",
        "g_intelligent_transmission",
        "g_auto_traffic_headlights",
        "g_rain_sensor",
        "g_suspension_auto_reset",
    ];

    private static readonly Dictionary<string, string> Labels = new(StringComparer.Ordinal)
    {
        ["g_trans"] = "Tipo de câmbio",
        ["g_hshifter_layout"] = "Layout do câmbio H",
        ["g_hshifter_split"] = "Divisão range/split",
        ["g_hshifter_layout_shifting"] = "Troca de marchas no layout H",
        ["g_hshifter_synchronized"] = "Câmbio H sincronizado",
        ["g_steer_anim_range"] = "Ângulo de rotação do volante",
        ["g_steer_autocenter"] = "Retorno automático do volante",
        ["g_pedal_clutch_range"] = "Curso da embreagem",
        ["g_brake_intensity"] = "Intensidade do freio",
        ["g_clutch_brake"] = "Freio com embreagem",
        ["g_input_configured"] = "Controles configurados",
        ["g_anti_slip"] = "Controle de tração (anti-slip)",
        ["g_abs"] = "ABS",
        ["g_bumps"] = "Solavancos da suspensão",
        ["g_trailer_cables_mode"] = "Cabos do reboque",
        ["g_intelligent_transmission"] = "Transmissão inteligente",
        ["g_auto_traffic_headlights"] = "Faróis automáticos no trânsito",
        ["g_rain_sensor"] = "Sensor de chuva",
        ["g_suspension_auto_reset"] = "Reset automático da suspensão",
    };

    public static string GetLabel(string key) => Labels.TryGetValue(key, out string? label) ? label : key;

    public static string FormatDisplayValue(string key, string? value)
    {
        if (value is null)
        {
            return "(ausente)";
        }

        return key switch
        {
            "g_trans" => value switch
            {
                "0" => $"{value} — Automático",
                "1" => $"{value} — Manual",
                "2" => $"{value} — Câmbio H",
                _ => value,
            },
            "g_hshifter_layout" => value switch
            {
                "range" => $"{value} — Range",
                "split" => $"{value} — Split",
                "range_split" => $"{value} — Range + Split",
                _ => value,
            },
            _ => value,
        };
    }
}
