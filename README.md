# ETS2 Control Keeper

Programa Windows para **não ter que reconfigurar os controles do Euro Truck Simulator 2 a cada perfil novo**.
Salve os controles de um perfil que já funciona (ex.: volante PXN V10 + pedais + câmbio) como um *preset* e aplique esse preset em qualquer perfil novo, com atualização automática dos GUIDs dos dispositivos, backup antes de alterar e restauração pela interface.

> **Fase 1:** presets, backup, aplicação com remapeamento de GUID, detecção de jogo aberto e restauração pela interface.  
> **Fase 2:** mapeador interativo genérico para qualquer volante DirectInput (captura de botões/POV ao vivo, catálogo de ações em pt-BR), na aba **Mapeador**.  
> **Fase 3:** captura de eixos analógicos (volante, acelerador, freio e embreagem) e lista **Principais** com as 24 funções mais usadas, na aba **Mapeador**.

## Como usar

1. Feche o Euro Truck Simulator 2.
2. Abra `dist\win-x64\Ets2ControlKeeper.App.exe` (não precisa instalar .NET).
3. Confira no topo se a pasta do ETS2 foi detectada (ex.: `Documentos\Euro Truck Simulator 2`), a versão do jogo e os dispositivos DirectInput conectados. Se preciso, use **Alterar pasta…**.
4. Na aba **Controles**:
   - Selecione um perfil que **já esteja com os controles configurados** e clique em **Salvar preset do perfil**. Dê um nome (ex.: `Volante PXN V10 — Completo`). Opcionalmente marque **Incluir ajustes de condução do config.cfg**.
   - Selecione o perfil de destino na lista de perfis, selecione o preset e clique em **Aplicar no perfil selecionado**.
   - A **prévia** mostra a estratégia, o que acontece com cada dispositivo (GUID igual, atualizado, ausente ou ambíguo), os arquivos que serão gravados, as chaves de câmbio/pedais/direção que mudam, os ajustes de condução e os avisos. Nada é alterado até clicar em **Aplicar preset**.
   - Opcionalmente marque/desmarque **Incluir os ajustes de condução do preset** na própria prévia; o plano é recalculado na hora.
5. Abra o ETS2 no perfil novo. Em **Opções → Controles** os controles já devem estar configurados.
6. Se algo der errado, vá na aba **Backups**, selecione o backup e clique em **Restaurar este backup**.

## Mapeador de botões, POV e eixos (aba Mapeador)

A aba **Mapeador** serve para completar os controles do volante que ainda não estão ligados a nenhuma ação — botões/POVs (ex.: ligar o motor) e eixos analógicos (volante, acelerador, freio e embreagem) — sem precisar abrir o jogo para isso.

1. Escolha o **perfil para mapear** na lista da esquerda (o perfil com `controls.sii` válido é sugerido automaticamente). O texto mostra qual perfil está sendo editado — as alterações vão para o `controls.sii` **desse** perfil.
2. O chip **Principais** já vem selecionado e mostra as **24 funções mais usadas**: os 4 eixos (Volante, Acelerador, Freio, Embreagem) e 20 ações de botão (Ligar/desligar motor, Freio de estacionamento, Freio motor, Subir/Reduzir marcha, Alternar faixa do câmbio (range), Setas, Pisca-alerta, Faróis, Farol alto, Lampejar farol, Buzina, Limpadores, Piloto automático, Alternar câmera, Olhar para a esquerda/direita, Mostrar espelhos, Abrir/fechar mapa). O contador **“Principais: x de 24 mapeados”** mostra o progresso; o restante continua nas categorias (Todas, Volante e pedais, Motor e ignição, Câmbio, etc.).
3. Filtre pela **busca** (ex.: `motor`, `seta`, `freio`, `eixo`) e/ou pelos **chips de categoria**. O contador no topo mostra quantas ações e eixos ainda estão sem vínculo físico.
4. Selecione a linha. O painel da direita mostra o vínculo atual (botão/POV ou eixo), a expressão do `controls.sii` e se é editável.
5. Clique em **Capturar botão ou POV** (ações) ou **Capturar eixo** (Volante, Acelerador, Freio, Embreagem):
   - **Botões/POV:** pressione o botão ou mova o POV no volante. O programa monitora os dispositivos DirectInput conectados com botões/POV.
   - **Eixos:** mova o volante ou pressione o acelerador, o freio ou a embreagem. O programa detecta qual eixo de qual dispositivo se moveu em relação à posição de repouso (o eixo é lido ao iniciar a captura) e mostra o nome do eixo e do dispositivo.
   - O que for detectado vira uma **alteração pendente** (nada é gravado ainda). Sinais do tipo errado — botão/POV numa linha de eixo, ou eixo numa ação — são ignorados com aviso.
   - Para remover o vínculo físico, use **Limpar botão** ou **Limpar eixo**.
   - Se o controle já estiver em uso por outra função, o conflito aparece em **Botão em uso por outra ação** ou **Eixo em uso por outra função**, com um atalho **Limpar botão** / **Limpar eixo** para liberar o controle na outra função.
6. Repita para outras funções. As pendências aparecem em **Alterações pendentes**; cada uma pode ser removida individualmente (✕) ou todas com **Descartar**.
7. Clique em **Aplicar mudanças**. A **prévia do mapeamento** mostra o antes/depois de cada linha `mix` e `input` alterada e os dispositivos; confirme em **Aplicar mudanças**. O backup automático do `controls.sii` é criado antes de gravar.
8. Para levar os vínculos novos aos perfis futuros, use **Atualizar preset existente…** (substitui o `controls.sii` do preset pelo estado atual do perfil) ou **Salvar como novo preset**.

### O que o mapeador altera (e o que não altera)

- **Ações (botões/POV):** somente o **termo físico de joystick** das linhas `mix` afetadas (ex.: `joy2.b17?0`, `joy2.pov1_left?0`). Teclado, mouse, interface, termos `semantical.*`, `memory()`, `modifier()` e o restante do arquivo ficam intactos.
- **Eixos:** somente o token de eixo da linha `input <nome> \`<slot>.<eixo>\`` de quatro funções: `j_steer` (Volante), `j_throttle` (Acelerador), `j_brake` (Freio) e `j_clutch` (Embreagem). As linhas complexas `mix steering`, `aforward`, `abackward` e `clutch`, as constantes de inversão e as zonas mortas **não** são reescritas. Os eixos DirectInput aceitos são X, Y, Z, Rx, Ry, Rz e os dois sliders (`x`, `y`, `z`, `rx`, `ry`, `rz`, `sl1`, `sl2`). Linhas `input` com expressão composta não são editáveis.
- Eixos de câmera (`j_look_ud`, `j_look_lr`) ficam de fora do mapeador; ajuste-os no jogo se precisar.
- Botões usam a numeração do DirectInput (botão 1 = `b1`). POVs cardinais usam `pov<N>_<up|down|left|right>` (ex.: `joy2.pov1_left?0`); POVs na diagonal são ignorados com aviso, porque o ETS2 só tem tokens cardinais.
- Ações com expressões compostas (com `memory(`, `modifier(`, contas ou namespaces desconhecidos) aparecem como **não editáveis** e não são tocadas.
- O mapeador não aplica mudanças com o jogo aberto (o botão de aplicar fica bloqueado); a captura pode continuar, mas nada é gravado até o jogo fechar.
- Se o `controls.sii` do perfil mudar no disco (jogo ou outro programa), um aviso aparece em **Alterações pendentes** e as pendências são mantidas sobre a versão antiga até você clicar em **Recarregar perfil** (que descarta as pendências) ou **Atualizar**.

### O que é salvo no preset

- `controls.sii` completo do perfil de origem (versão, bindings de teclado/volante, eixos, constantes).
- Chaves de câmbio, pedais e direção do `config_local.cfg` do perfil:
  `g_trans`, `g_hshifter_layout`, `g_hshifter_split`, `g_hshifter_layout_shifting`, `g_hshifter_synchronized`, `g_steer_anim_range`, `g_steer_autocenter`, `g_pedal_clutch_range`, `g_brake_intensity`, `g_clutch_brake`, `g_input_configured`.
- Opcionalmente (checkbox): ajustes de condução do `config.cfg` global:
  `g_anti_slip`, `g_abs`, `g_bumps`, `g_trailer_cables_mode`, `g_intelligent_transmission`, `g_auto_traffic_headlights`, `g_rain_sensor`, `g_suspension_auto_reset`. Nenhuma outra opção do `config.cfg` (gráficos, áudio, interface) é tocada.

### Estratégias de aplicação

| Situação do perfil destino | O que acontece |
|---|---|
| Não tem `controls.sii` | O `controls.sii` completo do preset é criado (`config_local.cfg` também é criado se o preset tiver essas chaves). |
| Mesma versão do jogo | O `controls.sii` do preset substitui o do destino; o `config_local.cfg` é atualizado por chave. |
| Versão diferente | **Sobreposição por chave**: a estrutura, a versão e as linhas do destino são preservadas; só as chaves lógicas (`tipo:nome`, ex.: `mix gear2`) presentes nos dois lados recebem o conteúdo do preset. Chaves do preset que não existem no destino são ignoradas com aviso. |
| `controls.sii` inválido | O arquivo é substituído pelo do preset, com aviso e cópia do arquivo antigo no backup. |

### GUIDs dos dispositivos

O `controls.sii` guarda, para cada dispositivo (`joy`, `joy2`, …), um par `{GUID de instância}|{GUID de produto}`. O GUID de instância muda quando o volante/pedais é ligado em outra porta USB. Ao aplicar:

- instância atual encontrada → nada muda;
- instância mudou, mas existe **exatamente um** dispositivo conectado com o mesmo GUID de produto → a instância é atualizada automaticamente (o GUID de produto é preservado);
- nenhum dispositivo com esse produto → GUID original mantido + **aviso** (o dispositivo pode não funcionar até ser reconectado);
- mais de um dispositivo com o mesmo produto → GUID mantido + **aviso** de ambiguidade (para não ligar o dispositivo errado).

### Segurança

- **Nunca escreve com o jogo aberto**: a aplicação, o salvamento e a restauração são bloqueados enquanto `eurotrucks2` estiver em execução, e o processo é checado de novo imediatamente antes de gravar.
- **Backup automático** antes de qualquer alteração (inclui os arquivos que não existiam, para poder removê-los ao restaurar).
- **Escrita atômica** (arquivo temporário + troca) e **validação pós-escrita** (versão e estrutura do `controls.sii` gerado).
- **Detecção de conflito**: se os arquivos do destino mudarem entre a prévia e o clique em aplicar, a aplicação é recusada sem gravar (com rollback se a escrita falhar no meio).
- A restauração guarda primeiro o estado atual em um novo backup de segurança.
- O programa **não toca em saves** nem em `Steam\userdata`. Só lê/escreve `controls.sii`, `config_local.cfg` do perfil e as chaves listadas do `config.cfg` global.

### Onde ficam os dados do programa

Tudo em `%LocalAppData%\Ets2ControlKeeper\` (fora da pasta do jogo e dos saves):

- `Presets\<id>\preset.json` + `controls.sii`
- `Backups\<id>\manifest.json` + `files\`
- `settings.json` (pasta do ETS2 escolhida manualmente, se houver)
- `crash.log` (somente se ocorrer um erro inesperado)

## Estrutura do projeto

```
Ets2ControlKeeper.sln
src/
  Ets2ControlKeeper.Core/   biblioteca .NET 10 (sem dependência de UI)
    Sii/                    parser/escrita de controls.sii, remapeamento de GUID, overlay por chave
    Config/                 overlay por chave de config_local.cfg / config.cfg
    Game/                   localização da pasta do ETS2, leitura de perfis e versão, detecção do processo
    Presets/ Backups/       armazenamento em %LocalAppData%
    Services/               PresetService, ApplyPlanner, ApplyService
    Mapping/                tokens físicos, expressões, catálogo pt-BR, planejador/executor de edição,
                            edição de eixos (linhas input), detecção de movimento de eixo,
                            resolução de captura (GUID/slot) e conflitos de botão/eixo
  Ets2ControlKeeper.App/    aplicativo WPF (net10.0-windows) + Vortice.DirectInput
    Services/               captura DirectInput ao vivo (DirectInputCaptureSession), sondagem de dispositivos
    Views/                  MapperView (aba Mapeador) e modais (prévia, prévia do mapeamento, salvar/atualizar preset, diálogos)
    MainWindow.*            janela principal com as abas Controles, Mapeador e Backups
    Presentation/ Themes/   modelos de linha e estilos escuros
tests/
  Ets2ControlKeeper.Core.Tests/   testes xUnit (189 testes) com fixtures reais
dist/win-x64/               executável publicado self-contained
```

## Compilar, testar e publicar

Requer o .NET SDK 10 (com o runtime `Microsoft.WindowsDesktop.App` para compilar/rodar o app WPF; o executável publicado em `dist\win-x64` é self-contained e não precisa de .NET instalado):

```powershell
dotnet build Ets2ControlKeeper.sln
dotnet test tests\Ets2ControlKeeper.Core.Tests\Ets2ControlKeeper.Core.Tests.csproj
dotnet publish src\Ets2ControlKeeper.App\Ets2ControlKeeper.App.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
  -p:DebugType=none -o dist\win-x64
```

Os testes usam somente pastas temporárias; nenhum teste altera o perfil real do usuário.

## Limitações conhecidas

- O `profile.sii` do ETS2 é binário/criptografado; o nome legível do perfil vem da decodificação hexadecimal do nome da pasta (ex.: `44726167686F756C` → `Draghoul`).
- O preset salva o `controls.sii` como está no perfil de origem; binds de botões do volante que ainda não foram mapeados no jogo continuam conforme estavam (não são inventados) até serem mapeados na aba **Mapeador**.
- A sobreposição por chave em versões diferentes depende de os nomes lógicos (`tipo:nome`, ex.: `mix gear2`) serem os mesmos entre as versões; chaves ausentes no destino são ignoradas e reportadas na prévia.
- O mapeador só edita ações do catálogo com binding simples de botão/tecla em linhas `mix` e as quatro linhas `input` de eixo (`j_steer`, `j_throttle`, `j_brake`, `j_clutch`); ações com `memory()`, `modifier()`, contas ou namespaces desconhecidos (ex.: câmeras compostas, `ui_joy.*`) ficam de fora.
- O mapeador não tem botão de **inverter** eixo nem tela de **calibração** (ângulo de direção, zonas mortas, intensidade de freio); para isso, use o assistente de controles do próprio ETS2. A inversão existente no `controls.sii` é preservada.
- Só os quatro eixos principais são capturáveis; eixos de câmera (`j_look_ud`, `j_look_lr`) não aparecem no mapeador.
- POVs na diagonal não têm token no ETS2 e são ignorados durante a captura (com aviso). O POV é gravado como `pov<N>_<direção>?0` (ex.: `joy2.pov1_left?0`), o mesmo formato usado pelo jogo.
- A captura DirectInput só vê os dispositivos conectados no momento em que é iniciada; se conectar o volante depois, cancele a captura e inicie de novo.
- Se o volante for reconectado em outra porta USB, o slot do dispositivo é resolvido pelo GUID de produto (mesma lógica da aplicação de preset); dispositivos ausentes ou ambíguos não podem ser capturados.
