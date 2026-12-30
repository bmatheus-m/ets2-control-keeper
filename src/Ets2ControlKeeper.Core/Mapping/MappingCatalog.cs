using Ets2ControlKeeper.Core.Sii;

namespace Ets2ControlKeeper.Core.Mapping;

public static class MappingCategories
{
    public const string Axes = "Volante e pedais";
    public const string Engine = "Motor e ignição";
    public const string Transmission = "Câmbio";
    public const string Brakes = "Freios e auxiliares";
    public const string Lights = "Luzes e sinalização";
    public const string Driving = "Limpadores e condução";
    public const string Axles = "Eixos e suspensão";
    public const string Cabin = "Cabine e janelas";
    public const string Camera = "Câmeras e visão";
    public const string Interface = "Interface e mapa";
    public const string Menu = "Menu e navegação";
    public const string Trailer = "Reboque e carga";

    public static readonly IReadOnlyList<string> Order =
    [
        Axes,
        Engine,
        Transmission,
        Brakes,
        Lights,
        Driving,
        Axles,
        Cabin,
        Camera,
        Interface,
        Menu,
        Trailer,
    ];
}

/// <summary>Ação lógica do ETS2 (linha "mix &lt;nome&gt;" do controls.sii) com rótulo em português.</summary>
public sealed record MappingActionDefinition(string Name, string Category, string Label, string Hint = "", bool Featured = false);

/// <summary>Ação do catálogo presente no controls.sii analisado, com a expressão atual.</summary>
public sealed record MappingActionBinding(
    MappingActionDefinition Definition,
    ControlsLine Line,
    BindingExpressionInfo Analysis)
{
    public string Name => Definition.Name;

    public string Label => Definition.Label;

    public string Category => Definition.Category;

    public string Expression => Line.Expression;
}

/// <summary>
/// Catálogo de ações do ETS2 em pt-BR. Somente ações presentes no arquivo do perfil são oferecidas,
/// então versões diferentes do jogo continuam funcionando sem quebrar o mapeador.
/// </summary>
public static class MappingCatalog
{
    private static readonly IReadOnlyList<MappingActionDefinition> Definitions = BuildDefinitions();

    private static readonly Dictionary<string, MappingActionDefinition> ByName =
        Definitions.ToDictionary(d => d.Name, StringComparer.Ordinal);

    public static IReadOnlyList<MappingActionDefinition> All => Definitions;

    public static IReadOnlyList<MappingActionBinding> Resolve(ControlsDocument document)
    {
        var result = new List<MappingActionBinding>();
        foreach (MappingActionDefinition definition in Definitions)
        {
            ControlsLine? line = document.Find("mix", definition.Name);
            if (line is null)
            {
                continue;
            }

            result.Add(new MappingActionBinding(definition, line, BindingExpression.Analyze(line.Expression)));
        }

        return result;
    }

    public static MappingActionDefinition? Find(string actionName) =>
        ByName.TryGetValue(actionName ?? string.Empty, out MappingActionDefinition? definition) ? definition : null;

    public static string? GetLabel(string actionName) => Find(actionName)?.Label;

    public static string DisplayName(string actionName)
    {
        MappingActionDefinition? definition = Find(actionName);
        return definition is null ? actionName : $"{definition.Label} ({actionName})";
    }

    private static List<MappingActionDefinition> BuildDefinitions()
    {
        const string engine = MappingCategories.Engine;
        const string transmission = MappingCategories.Transmission;
        const string brakes = MappingCategories.Brakes;
        const string lights = MappingCategories.Lights;
        const string driving = MappingCategories.Driving;
        const string axles = MappingCategories.Axles;
        const string cabin = MappingCategories.Cabin;
        const string camera = MappingCategories.Camera;
        const string ui = MappingCategories.Interface;
        const string menu = MappingCategories.Menu;
        const string trailer = MappingCategories.Trailer;

        var list = new List<MappingActionDefinition>();
        void Add(string name, string category, string label, string hint = "") =>
            list.Add(new MappingActionDefinition(name, category, label, hint));
        // Controles principais: aparecem no filtro "Principais" do mapeador.
        void AddFeatured(string name, string category, string label, string hint = "") =>
            list.Add(new MappingActionDefinition(name, category, label, hint, Featured: true));

        // Motor e ignição
        AddFeatured("engine", engine, "Ligar/desligar motor", "Liga e desliga o motor (tecla padrão: E).");
        Add("engineelect", engine, "Partida elétrica do motor", "Motor de arranque elétrico, para caminhões com ignição eletrônica.");
        Add("ignitionon", engine, "Ligar ignição");
        Add("ignitionoff", engine, "Desligar ignição");
        Add("ignitionstrt", engine, "Dar partida (ignição)", "Aciona a partida mantendo a ignição ligada.");

        // Câmbio
        AddFeatured("gearup", transmission, "Subir marcha", "Marcha acima (padrão: Shift).");
        AddFeatured("geardown", transmission, "Reduzir marcha", "Marcha abaixo (padrão: Ctrl).");
        AddFeatured("gearsel1tgl", transmission, "Alternar faixa do câmbio (range)", "Botão de faixa do câmbio H (range/splitter).");
        Add("gearsel1on", transmission, "Faixa do câmbio 1 — ativar");
        Add("gearsel1off", transmission, "Faixa do câmbio 1 — desativar");
        Add("gearsel2tgl", transmission, "Alternar seletor de câmbio 2");
        Add("gearsel2on", transmission, "Seletor de câmbio 2 — ativar");
        Add("gearsel2off", transmission, "Seletor de câmbio 2 — desativar");
        for (int gear = 1; gear <= 16; gear++)
        {
            Add($"gear{gear}", transmission, $"Marcha {gear}", "Posição do câmbio H / botão de marcha.");
        }

        // Freios e auxiliares
        AddFeatured("parkingbrake", brakes, "Freio de estacionamento", "Freio de mão (padrão: Espaço).");
        Add("trailerbrake", brakes, "Freio do reboque");
        AddFeatured("motorbrake", brakes, "Freio motor", "Freio motor (padrão: B).");
        Add("engbraketog", brakes, "Alternar freio motor");
        Add("engbrakeup", brakes, "Aumentar potência do freio motor");
        Add("engbrakedwn", brakes, "Reduzir potência do freio motor");
        Add("engbrakeauto", brakes, "Freio motor automático");
        Add("retarderup", brakes, "Aumentar retarder");
        Add("retarderdown", brakes, "Reduzir retarder");
        for (int level = 0; level <= 5; level++)
        {
            Add($"retarder{level}", brakes, $"Retarder no nível {level}");
        }

        Add("retarderauto", brakes, "Retarder automático");
        Add("embrake", brakes, "Freio de emergência");

        // Luzes e sinalização
        AddFeatured("light", lights, "Faróis (ciclar)", "Alterna entre luzes apagadas, estacionamento e faróis (padrão: L).");
        Add("lightoff", lights, "Luzes apagadas");
        Add("lightpark", lights, "Luzes de estacionamento");
        Add("lighton", lights, "Faróis acesos");
        AddFeatured("hblight", lights, "Farol alto", "Luz alta (padrão: K).");
        AddFeatured("lblinker", lights, "Seta esquerda");
        Add("lblinkerh", lights, "Seta esquerda (modo alternativo)");
        AddFeatured("rblinker", lights, "Seta direita");
        Add("rblinkerh", lights, "Seta direita (modo alternativo)");
        AddFeatured("flasher4way", lights, "Pisca-alerta", "Liga os quatro piscas (padrão: F).");
        Add("beacon", lights, "Giroflex / luz de emergência", "Luz de alerta no teto (padrão: O).");
        Add("cabinlight", lights, "Luz da cabine");
        AddFeatured("lighthorn", lights, "Lampejar farol", "Dá um lampejo nos faróis (padrão: J).");
        AddFeatured("horn", lights, "Buzina", "Buzina elétrica (padrão: H).");
        Add("airhorn", lights, "Buzina a ar", "Buzina de ar comprimido (padrão: N).");

        // Limpadores e condução
        AddFeatured("wipers", driving, "Limpadores (ciclar)", "Percorre as velocidades do limpador (padrão: P).");
        Add("wipersback", driving, "Limpadores (modo anterior)");
        Add("wipers0", driving, "Limpador desligado");
        Add("wipers1", driving, "Limpador intermitente");
        Add("wipers2", driving, "Limpador lento");
        Add("wipers3", driving, "Limpador rápido");
        Add("wipers4", driving, "Limpador velocidade máxima");
        AddFeatured("cruiectrl", driving, "Piloto automático (ligar/desligar)", "Piloto automático (padrão: C).");
        Add("cruiectrlinc", driving, "Piloto automático — aumentar velocidade");
        Add("cruiectrldec", driving, "Piloto automático — reduzir velocidade");
        Add("cruiectrlres", driving, "Piloto automático — retomar");
        Add("accmode", driving, "Alternar modo ACC", "Modo do controle de cruzeiro adaptativo.");
        Add("laneassist", driving, "Assistente de faixa");
        Add("laneassmode", driving, "Modo do assistente de faixa");
        Add("tranpwrmode", driving, "Alternar modo de potência", "Modo de potência do trem de força (Eco/Normal/High).");
        Add("quickpark", driving, "Estacionamento rápido", "Estaciona o caminhão rapidamente (padrão: Q).");

        // Eixos e suspensão
        Add("liftaxle", axles, "Levantar eixo", "Levanta/abaixa o eixo elevável (padrão: U).");
        Add("liftaxlet", axles, "Levantar eixo (alternar)");
        Add("slideaxlefwd", axles, "Deslizar eixo para frente");
        Add("slideaxlebwd", axles, "Deslizar eixo para trás");
        Add("slideaxleman", axles, "Mover eixo manualmente");
        Add("frontsuspup", axles, "Subir suspensão dianteira");
        Add("frontsuspdwn", axles, "Descer suspensão dianteira");
        Add("rearsuspup", axles, "Subir suspensão traseira");
        Add("rearsuspdwn", axles, "Descer suspensão traseira");
        Add("suspreset", axles, "Resetar suspensão");
        Add("trlrsuspup", axles, "Subir suspensão do reboque");
        Add("trlrsuspdwn", axles, "Descer suspensão do reboque");
        Add("diflock", axles, "Bloqueio do diferencial", "Bloqueio do diferencial (padrão: V).");

        // Cabine e janelas
        Add("rwinopen", cabin, "Abrir janela direita");
        Add("rwinclose", cabin, "Fechar janela direita");
        Add("lwinopen", cabin, "Abrir janela esquerda");
        Add("lwinclose", cabin, "Fechar janela esquerda");
        Add("winlshadeup", cabin, "Subir cortina esquerda");
        Add("winlshadedwn", cabin, "Descer cortina esquerda");
        Add("winrshadeup", cabin, "Subir cortina direita");
        Add("winrshadedwn", cabin, "Descer cortina direita");
        Add("entrdoors", cabin, "Portas da cabine");

        // Câmeras e visão
        for (int cam = 1; cam <= 8; cam++)
        {
            Add($"cam{cam}", camera, $"Câmera {cam}", "Câmera fixa do caminhão.");
        }

        AddFeatured("camcycle", camera, "Alternar câmera", "Passa para a próxima câmera.");
        Add("camreset", camera, "Centralizar câmera");
        Add("camrotate", camera, "Girar câmera com o mouse");
        Add("camzoomin", camera, "Aproximar câmera");
        Add("camzoomout", camera, "Afastar câmera");
        Add("camzoom", camera, "Zoom da câmera");
        Add("camfwd", camera, "Câmera — avançar");
        Add("camback", camera, "Câmera — recuar");
        Add("camleft", camera, "Câmera — esquerda");
        Add("camright", camera, "Câmera — direita");
        Add("camup", camera, "Câmera — subir");
        Add("camdown", camera, "Câmera — descer");
        Add("cammove", camera, "Mover câmera com o mouse");
        AddFeatured("lookleft", camera, "Olhar para a esquerda", "Olhar rápido para a esquerda (padrão: / do teclado numérico).");
        AddFeatured("lookright", camera, "Olhar para a direita", "Olhar rápido para a direita (padrão: * do teclado numérico).");
        for (int pos = 1; pos <= 9; pos++)
        {
            Add($"lookpos{pos}", camera, $"Posição de olhar {pos}");
        }

        AddFeatured("showmirrors", camera, "Mostrar espelhos", "Espelhos virtuais na tela (padrão: F2).");
        Add("showhud", camera, "Mostrar/ocultar HUD", "Painel de informações na tela (padrão: F3).");
        Add("parking_cams", camera, "Câmeras de estacionamento");

        // Interface e mapa
        AddFeatured("navmap", ui, "Abrir/fechar mapa", "Mapa e navegação (padrão: M).");
        Add("display", ui, "Alternar display do painel", "Troca as informações do display do caminhão (padrão: I).");
        Add("mapcenter", ui, "Centralizar mapa");
        Add("dashmapzoom", ui, "Zoom do mapa no painel");
        Add("photo_mode", ui, "Modo foto", "Abre o modo foto (padrão: =).");
        Add("pause", ui, "Pausar jogo", "Pausa o jogo (padrão: Pause).");
        Add("screenshot", ui, "Captura de tela", "Salva uma captura de tela (padrão: F10).");
        Add("quicksave", ui, "Salvar jogo rápido");
        Add("quickload", ui, "Carregar jogo rápido");
        Add("radio", ui, "Rádio (ligar/desligar)", "Liga/desliga o rádio (padrão: R).");
        Add("radiotoggle", ui, "Alternar rádio");
        Add("radionext", ui, "Rádio — próxima estação");
        Add("radioprev", ui, "Rádio — estação anterior");
        Add("radioup", ui, "Rádio — subir frequência");
        Add("radiodown", ui, "Rádio — descer frequência");
        Add("radiofav", ui, "Rádio — favorito");
        Add("infotainment", ui, "Infoentretenimento");
        Add("tripreset", ui, "Zerar computador de bordo");

        // Menu e navegação
        Add("activate", menu, "Confirmar / ativar", "Aceita a opção selecionada nos menus (padrão: Enter).");
        Add("back", menu, "Voltar");
        Add("skip", menu, "Pular");
        Add("menu", menu, "Abrir/fechar menu", "Menu do jogo (padrão: Esc).");
        Add("adjuster", menu, "Ajustes rápidos", "Abre os ajustes rápidos (padrão: F4).");
        Add("services", menu, "Serviços", "Menu de serviços e concessionárias (padrão: F7).");
        Add("chat_act", menu, "Chat");
        Add("quick_chat", menu, "Chat rápido");
        Add("name_tags", menu, "Mostrar etiquetas de nome");
        Add("cycl_zoom", menu, "Alternar zoom");

        // Reboque e carga
        Add("attach", trailer, "Acoplar/desacoplar reboque", "Acopla ou desacopla o reboque (padrão: T).");

        return list;
    }
}

/// <summary>Função analógica do ETS2 ligada por uma linha "input &lt;nome&gt;" do controls.sii.</summary>
public sealed record MappingAxisDefinition(string InputName, string Category, string Label, string Hint = "", bool Featured = false);

/// <summary>Função analógica presente no controls.sii analisado, com o eixo atual (se houver).</summary>
public sealed record MappingAxisBinding(
    MappingAxisDefinition Definition,
    ControlsLine Line,
    PhysicalToken? Token,
    bool IsEditable,
    string? Reason)
{
    public string Name => Definition.InputName;

    public string Label => Definition.Label;

    public string Category => Definition.Category;

    public string Expression => Line.Expression;
}

/// <summary>
/// Catálogo de eixos analógicos editáveis (volante, acelerador, freio e embreagem).
/// Cada função é uma linha "input" que aponta para um único eixo de joystick (ex.: joy2.x);
/// as expressões mix que consomem j_steer, j_throttle etc. não são alteradas.
/// Eixos de câmera (j_look_ud, j_look_lr) ficam de fora.
/// </summary>
public static class MappingAxisCatalog
{
    private static readonly IReadOnlyList<MappingAxisDefinition> Definitions =
    [
        new("j_steer", MappingCategories.Axes, "Volante", "Eixo analógico do volante (direção). As expressões de direção e as constantes de calibração não são alteradas.", true),
        new("j_throttle", MappingCategories.Axes, "Acelerador", "Eixo analógico do acelerador. A zona morta e a inversão atuais continuam valendo.", true),
        new("j_brake", MappingCategories.Axes, "Freio", "Eixo analógico do freio de serviço (pedal do meio). A zona morta e a inversão atuais continuam valendo.", true),
        new("j_clutch", MappingCategories.Axes, "Embreagem", "Eixo analógico da embreagem (pedal esquerdo). A zona morta e a inversão atuais continuam valendo.", true),
    ];

    private static readonly Dictionary<string, MappingAxisDefinition> ByName =
        Definitions.ToDictionary(d => d.InputName, StringComparer.Ordinal);

    public static IReadOnlyList<MappingAxisDefinition> All => Definitions;

    public static IReadOnlyList<MappingAxisBinding> Resolve(ControlsDocument document)
    {
        var result = new List<MappingAxisBinding>();
        foreach (MappingAxisDefinition definition in Definitions)
        {
            ControlsLine? line = document.Find("input", definition.InputName);
            if (line is null)
            {
                continue;
            }

            string expression = line.Expression;
            bool editable = AxisBinding.TryParseToken(expression, out PhysicalToken? token);
            result.Add(new MappingAxisBinding(
                definition,
                line,
                token,
                editable,
                editable ? null : "A linha input usa uma expressão que o mapeador não altera (só um eixo de joystick simples, ex.: joy2.x)."));
        }

        return result;
    }

    public static MappingAxisDefinition? Find(string inputName) =>
        ByName.TryGetValue(inputName ?? string.Empty, out MappingAxisDefinition? definition) ? definition : null;

    public static string? GetLabel(string inputName) => Find(inputName)?.Label;

    public static string DisplayName(string inputName)
    {
        MappingAxisDefinition? definition = Find(inputName);
        return definition is null ? inputName : $"{definition.Label} ({inputName})";
    }
}
