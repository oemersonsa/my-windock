# Dock

Um dock no estilo do macOS para Windows 11, feito em WPF (.NET 10). Ele substitui a barra de tarefas: reúne os aplicativos fixados, as janelas abertas, o Menu Iniciar e uma área de sistema com bateria, hora e data.

![Dock](docs/dock.png)

## Recursos

- **Aparência de vidro**: fundo translúcido com transparência ajustável (10% a 100%), bordas suaves e brilho superior.
- **Ícones nítidos**: extração em 256 px via `IShellItemImageFactory` e redução com `HighQuality`, sem serrilhado.
- **Ampliação estilo macOS**: os ícones crescem e se afastam com mola suave e ponteiro filtrado, sem tremores.
- **Aplicativos fixados + janelas abertas**: os fixados aparecem primeiro, na ordem escolhida; os demais aplicativos entram automaticamente conforme são abertos.
- **Navegadores com perfis separados**: cada janela do Chrome, Edge, Brave, Vivaldi e Opera vira um ícone próprio, com o título da janela no tooltip — perfis diferentes não são mais agrupados.
- **Gaveta de ícones ocultos**: o botão de seta abre uma gaveta com os fixados que você escondeu. Arraste um ícone do dock para a gaveta para ocultá-lo e arraste-o de volta para mostrá-lo.
- **Menu Iniciar** integrado (clique no ícone de quadrados) e **menu de energia** (Win+X) com o botão direito.
- **Área de sistema**: Wi-Fi com nome da rede e sinal, volume com controle deslizante, idioma do teclado, bateria com percentual e cor por estado, hora e data. Clique na hora abre as notificações/calendário; clique na bateria abre a economia de bateria.
- **Menus do sistema**: clique no Wi-Fi abre as configurações rápidas (Win+A); clique no volume abre o controle de volume; clique no idioma alterna o teclado (Win+Espaço) e o botão direito lista os layouts.
- **Substitui a barra de tarefas**: oculta a barra do Windows (com restauração automática de segurança) ou convive com ela, se você preferir.
- **Janelas acima do dock**: opcionalmente, janelas maximizadas param acima do dock, como acontecia com a barra de tarefas.
- **Auto-ocultar em tela cheia**: o dock desaparece em jogos, vídeos e apresentações.
- **Arrastar e soltar**: arraste um `.exe` ou `.lnk` para cima do dock para fixar; para a gaveta, para já entrar oculto.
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
| Clique com o botão direito em um app | Lista de janelas, nova janela, fixar/remover, mover, ocultar na gaveta e fechar tudo. |
| Clique do meio em um app | Abre uma nova instância. |
| Botão direito no fundo do dock | Configurações, importar fixados, ocultar barra, menu de energia e sair. |
| Arrastar `.exe` / `.lnk` para o dock | Fixa o aplicativo (copiando o atalho). |
| Arrastar um ícone do dock para a gaveta | Oculta o ícone do dock. |
| Arrastar um ícone da gaveta para o dock | Volta a mostrar o ícone. |
| Clique no Wi-Fi | Abre as configurações rápidas do Windows (redes). |
| Clique no volume | Abre o controle de volume (arraste ou use Silenciar). |
| Clique no idioma | Alterna o teclado (Win+Espaço). Botão direito lista os layouts. |

## Configurações

Aberto pelo menu do dock (botão direito → **Configurações do Dock…**):

- Transparência do fundo (10–100%)
- Altura do dock (48–76 px)
- Tamanho dos ícones (24 px até a altura − 16)
- Ocultar a barra de tarefas do Windows
- Ocultar o dock em tela cheia
- Janelas maximizadas acima do dock
- Iniciar com o Windows
- Importar fixados / restaurar padrão

As mudanças são aplicadas na hora.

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
- Os ícones da bandeja de terceiros (ao lado do relógio) não são espelhados; a área de sistema mostra Wi-Fi, volume, idioma, bateria, hora e data.
- Ocultar a barra do Windows é feito via API não oficial (`ShowWindow` em `Shell_TrayWnd`). Atualizações do Windows podem mudar esse comportamento.
- O Wi-Fi usa a API WLAN; o nome da rede só aparece se a localização do Windows estiver permitida. Sem essa permissão, o ícone mostra apenas se há conexão.
- O Menu Iniciar é aberto simulando a tecla Windows; o menu em si continua sendo o do Windows 11.

## Estrutura do projeto

```
Dock.csproj              projeto WPF (.NET 10)
app.manifest             DPI por monitor (PerMonitorV2)
App.xaml / App.xaml.cs   inicialização, instância única e watchdog
MainWindow.xaml(.cs)     dock: layout, ampliação, cliques, gaveta e popups
SettingsWindow.xaml(.cs) janela de configurações
Native.cs                interop Win32 (janelas, barra, área útil, bateria, teclado, tema)
Controls/IconSlot.cs     controle de cada ícone (estado e transformações)
Services/                configuração, atalhos, ícones, janelas, áudio, Wi-Fi, teclado, startup
Themes/Controls.xaml     estilos escuros de menus, sliders, botões e toggles
Models/DockModels.cs     modelos de dados
```
