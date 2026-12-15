# Dock

Um dock no estilo do macOS para Windows 11, feito em WPF (.NET 10). Ele substitui a barra de tarefas: reúne os aplicativos fixados, as janelas abertas, o Menu Iniciar e uma área de sistema com Wi-Fi, volume, bateria e relógio.

![Dock com o ícone do WhatsApp ampliado pelo efeito de magnificação](docs/dock-magnification.png)

*Na captura, o WhatsApp está ampliado pelo efeito de magnificação ao passar o mouse; **GL** e **PD** são janelas do Chrome em perfis diferentes, cada uma com seu ícone.*

## Recursos

- **Aparência de vidro**: fundo translúcido com transparência ajustável (10% a 100%), bordas suaves e brilho superior.
- **Ícones nítidos**: extração em 256 px via `IShellItemImageFactory` e redução com `HighQuality`, sem serrilhado.
- **Magnificação estilo macOS**: ao passar o mouse, o ícone sob o cursor cresce até 1,65x e os vizinhos crescem proporcionalmente, com interpolação por cosseno, mola suave e origem no centro-inferior. A fileira se redistribui sem sobreposição e todos voltam ao tamanho normal quando o cursor sai.
- **Toque de clique**: um salto curto e discreto confirma o clique, sem interferir na magnificação.
- **Aplicativos fixados + janelas abertas**: os fixados aparecem primeiro, na ordem escolhida; os demais aplicativos entram automaticamente conforme são abertos.
- **Navegadores com perfis separados**: cada perfil do Chrome, Edge, Brave, Vivaldi e Opera vira um ícone próprio, com um selo circular com as iniciais e a cor do perfil. Várias janelas do mesmo perfil são agrupadas; perfis diferentes permanecem separados mesmo com o navegador já aberto. Clique com o botão direito em um perfil para fixá-lo no dock: o item fixado reabre exatamente aquele perfil (`--profile-directory` / `--user-data-dir`).
- **Aplicativos da Microsoft Store**: o dock guarda o AppUserModelID (AUMID) além do caminho. Assim, WhatsApp, Terminal e outros aplicativos empacotados continuam fixados, abrem pela identidade do pacote e mantêm o ícone mesmo depois de uma atualização do aplicativo.
- **Menu Iniciar** integrado (clique no ícone de quadrados) e **menu de energia** (Win+X) com o botão direito.
- **Área de sistema em pílula**: Wi-Fi (barras por sinal, Ethernet, sem internet), volume e bateria reunidos em um único botão arredondado, com glifos Segoe Fluent/MDL2 preenchidos e fundo sutil no hover/pressionar. A bateria troca de glifo por nível (carregando, na tomada, cheia, economia de energia ou desconhecida) e de cor com significado: amarela abaixo de 20%, vermelha abaixo de 10% e verde ao carregar. Hora e data usam Segoe UI Variable. Clique na hora abre as notificações/calendário; clique na bateria abre a economia de energia.
- **Menus do sistema**: clique no Wi-Fi abre as configurações rápidas (Win+A); clique no volume abre o controle de volume.
- **Substitui a barra de tarefas**: oculta a barra do Windows (com restauração automática de segurança) ou convive com ela, se você preferir.
- **Janelas acima do dock**: opcionalmente, janelas maximizadas param acima do dock, como acontecia com a barra de tarefas. Ao ativar a opção, maximize a janela de novo (Win+↑) para que ela se ajuste.
- **Auto-ocultar em tela cheia**: o dock desaparece em jogos, vídeos e apresentações.
- **Arrastar e soltar**: arraste um `.exe` ou `.lnk` para cima do dock para fixar.
- **Configurações em português**, acessíveis pelo menu do dock.

## Como executar

Requisitos: Windows 11 e .NET 10 SDK (ou apenas o runtime, se usar a versão publicada).

```powershell
# durante o desenvolvimento
dotnet run

# compilar e executar
dotnet build
.\bin\Debug\net10.0-windows\Dock.exe
```

Para gerar uma versão portátil (sem precisar instalar o .NET), execute:

```powershell
.\publicar.ps1
# gera a pasta publish\win-x64\ com Dock.exe e as bibliotecas
```

O modo padrão publica em **pasta**, que costuma ser menos sinalizado por antivírus. Se preferir um **único .exe** autoextraível (mais prático de mover, mas com mais chance de alerta do antivírus), use:

```powershell
.\publicar.ps1 -Unico
# gera publish\win-x64\Dock.exe
```

Também é possível criar um atalho na Área de Trabalho com `.\publicar.ps1 -Atalho`.

Opções de linha de comando:

| Opção | Efeito |
| --- | --- |
| `--sem-ocultar` / `--no-hide` | Abre o dock sem ocultar a barra de tarefas do Windows (modo seguro). |
| `--settings` | Abre o dock já com a janela de configurações. |
| `--watchdog <pid>` | Uso interno: espera o processo principal encerrar e restaura a barra de tarefas. |

## Primeiro uso

Na primeira execução o dock importa automaticamente os atalhos fixados na barra de tarefas do Windows. Se não encontrar nenhum, usa um conjunto padrão (Explorer, navegador, Notepad e Terminal).

Para importar de novo ou trocar a lista, clique com o botão direito no fundo do dock → **Importar fixados da barra de tarefas**.

## Interações

| Ação | Resultado |
| --- | --- |
| Clique esquerdo em um app fechado | Abre o aplicativo. |
| Clique esquerdo em um app ativo | Minimiza todas as janelas dele. |
| Clique esquerdo em um app em segundo plano | Traz a janela mais recente para frente. |
| Clique com o botão direito em um app | Lista de janelas, nova janela, fixar/remover, mover e fechar tudo. |
| Clique do meio em um app | Abre uma nova instância. |
| Botão direito no fundo do dock | Configurações, importar fixados, ocultar barra, menu de energia e sair. |
| Arrastar `.exe` / `.lnk` para o dock | Fixa o aplicativo. |
| Arrastar um ícone fixado para os lados | Reposiciona o ícone entre os fixados (a ordem é salva). |
| Clique no Wi-Fi | Abre as configurações rápidas do Windows (redes). |
| Clique no volume | Abre o controle de volume (arraste ou use Silenciar). |
| Clique na pílula (fundo) | Abre as configurações rápidas do Windows (Win+A). |
| Clique na bateria | Abre as configurações de bateria/economia de energia. |
| Clique no relógio | Abre notificações/calendário. |

## Configurações

Aberto pelo menu do dock (botão direito → **Configurações do Dock…**):

- Transparência do fundo (10–100%)
- Altura do dock (48–76 px)
- Tamanho dos ícones (24 px até a altura − 6; padrão 42 px)
- Ocultar a barra de tarefas do Windows
- Ocultar o dock em tela cheia
- Janelas maximizadas acima do dock
- Iniciar com o Windows
- Importar fixados / restaurar padrão

As mudanças são aplicadas na hora.

### Magnificação

Os parâmetros da magnificação ficam em `%APPDATA%\Dock\config.json`, no bloco `Magnification`. Edite o arquivo e reinicie o dock para aplicar:

| Parâmetro | Padrão | Efeito |
| --- | --- | --- |
| `MaxScale` | `1.65` | Ampliação máxima do ícone sob o cursor. |
| `InfluenceRadius` | `140` | Raio horizontal de influência, em DIPs. |
| `SpringStiffness` | `420` | Rigidez da mola que anima o tamanho. |
| `SpringDamping` | `34` | Amortecimento da mola (maior = retorno mais contido). |
| `Gap` | `2` | Espaço mínimo entre ícones ampliados. |
| `PointerSmoothing` | `26` | Suavização do ponteiro (maior = segue mais de perto). |

O tamanho normal dos ícones é o mesmo da opção **Tamanho dos ícones** (padrão 42 px). Com a ampliação máxima padrão, o ícone chega a cerca de 69 px.

## Arquivos e dados

| Caminho | Conteúdo |
| --- | --- |
| `%APPDATA%\Dock\config.json` | Configurações e lista de aplicativos fixados. |
| `%APPDATA%\Dock\dock.log` | Registro de erros e eventos. |
| `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` | Valor `Dock`, quando "Iniciar com o Windows" está ativo. |

## Segurança da barra de tarefas

Quando a opção de ocultar a barra está ativa, o dock inicia um processo auxiliar (`--watchdog`). Se o dock for encerrado de forma abrupta (falha, "Finalizar tarefa", encerramento do processo), o auxiliar espera o processo terminar e **devolve a barra de tarefas automaticamente**, além de liberar o espaço reservado para janelas maximizadas. Ao sair normalmente pelo menu, a barra também é restaurada.

Se algo der errado e a barra continuar oculta, execute o Gerenciador de Tarefas e reinicie o `explorer.exe`, ou abra o dock com `--sem-ocultar`.

## Solução de problemas

- **O antivírus alerta sobre o Dock.exe**: o executável é novo e não tem assinatura digital, então heurísticas podem sinalizá-lo. Prefira a publicação em pasta (`.\publicar.ps1`) e, se necessário, adicione uma exclusão para a pasta do Dock no antivírus.
- **A barra de tarefas do Windows não voltou**: reinicie o `explorer.exe` pelo Gerenciador de Tarefas ou abra o dock com `--sem-ocultar` e feche-o normalmente. Evite encerrar de uma vez todos os processos `Dock.exe`, pois isso também encerra o watchdog.
- **Um aplicativo abriu com o ícone errado**: remova e fixe novamente pelo menu do ícone; alguns atalhos da barra de tarefas guardam o ícone em cache no Windows.
- **O dock não aparece em um segundo monitor**: por enquanto ele fica apenas no monitor principal.

## Limitações conhecidas

- O dock é exibido apenas no monitor principal.
- Os ícones da área de notificação do Windows (bandeja) não são espelhados no dock; a área de sistema mostra apenas Wi-Fi, volume, bateria, hora e data.
- Ocultar a barra do Windows é feito via API não oficial (`ShowWindow` em `Shell_TrayWnd`). Atualizações do Windows podem mudar esse comportamento.
- O Wi-Fi usa a API WLAN; o nome da rede só aparece se a localização do Windows estiver permitida. Sem essa permissão, o ícone mostra apenas se há conexão. A detecção de "sem internet" usa uma sonda de conectividade em cache (a mesma URL do NCSI), então pode levar alguns segundos para refletir uma queda.
- A detecção da economia de energia lê o overlay de energia ativo no registro do Windows; é um indicador aproximado e pode não refletir todos os cenários de energia.
- Com "Ocultar o dock em tela cheia" ativo, o dock some quando um app entra em tela cheia (jogos, players, F11) e reaparece ao encostar o mouse na borda inferior. A detecção usa estilo/geometria da janela em primeiro plano; o botão de tela cheia dentro de um vídeo do navegador pode não ser detectado em todos os casos, pois alguns navegadores mantêm a janela maximizada sem moldura tanto no uso normal quanto no vídeo.
- O Menu Iniciar é aberto simulando a tecla Windows; o menu em si continua sendo o do Windows 11.
- Janelas que já estavam maximizadas quando o dock iniciou só passam a respeitar o espaço reservado depois de serem maximizadas novamente (Win+↑).

## Estrutura do projeto

```
Dock.csproj              projeto WPF (.NET 10)
app.manifest             DPI por monitor (PerMonitorV2)
App.xaml / App.xaml.cs   inicialização, instância única e watchdog
MainWindow.xaml(.cs)     dock: layout, cliques e popups
SettingsWindow.xaml(.cs) janela de configurações
Native.cs                interop Win32 (janelas, barra, área útil, bateria, tema)
Controls/IconSlot.cs     controle de cada ícone (estado, salto e transformações)
Controls/SystemTray      área de sistema: pílula Wi-Fi/volume/bateria e relógio
                         (SystemTray.xaml(.cs) + SystemTrayViewModel.cs)
Services/                configuração, magnificação, atalhos, ícones, perfis de navegador,
                         janelas, áudio, Wi-Fi, startup
Themes/Controls.xaml     estilos escuros de menus, sliders, botões e toggles
Themes/Glyphs.xaml       dicionário único de glifos (Segoe Fluent/MDL2) da área de sistema
Models/DockModels.cs     modelos de dados
```
