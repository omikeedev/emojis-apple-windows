<p align="center"><img src="docs/app.png" width="420" alt="Mudar Emojis"></p>

# Mudar Emojis

Troca os emojis do Windows 10 e 11 pelos do iPhone. Vale pro sistema todo: Chrome, Edge, Opera, Brave, Discord no navegador, Explorer, WhatsApp Web, painel de emojis (tecla Windows + .) e também o Firefox.

**[Baixar EmojisApple.exe](https://github.com/omikeedev/emojis-apple-windows/releases/latest/download/EmojisApple.exe)**

## Como usar

1. Abre o `EmojisApple.exe` e aceita o pedido de administrador.
2. Clica em **Instalar** e espera o download (uns 245 MB).
3. Clica em **Reiniciar agora**. Depois do reinício os emojis já são os da Apple.

<img src="docs/fluxo.png" alt="Instalar, baixar e reiniciar">

Pra voltar pros emojis do Windows, abre o app de novo e clica em **Voltar pros emojis do Windows**.

### "O Windows protegeu o computador"

O app ainda não tem assinatura digital, então o Windows mostra esse aviso na primeira vez. Clica em **Mais informações** e depois em **Executar assim mesmo**. O código está todo aqui no repositório, e o `.exe` da página de releases é compilado pelo próprio GitHub a partir dele.

## Como funciona

O Windows guarda os emojis no arquivo `C:\Windows\Fonts\seguiemj.ttf`, que fica em uso o tempo todo. Por isso a troca é agendada pro próximo reinício, do mesmo jeito que o Windows Update faz com arquivos do sistema.

- Antes de trocar, o app guarda uma cópia do arquivo original em `C:\ProgramData\EmojisApple\backup`. É dela que sai o "voltar".
- O cache de fontes do Windows é limpo, senão alguns apps continuam mostrando os emojis antigos.
- O Firefox traz a própria fonte de emojis e não lê o formato da fonte da Apple no Windows. Se ele estiver instalado, o app gera uma versão compatível e coloca na pasta do Firefox. Os outros navegadores usam a fonte do sistema e não precisam de nada.

Uma atualização grande do Windows pode trazer os emojis originais de volta. Aí é só rodar o app de novo.

## Compilar

Não precisa de Visual Studio. O compilador C# que vem no Windows dá conta:

```powershell
.\app\build.ps1            # bin\EmojisApple.exe
.\app\build.ps1 -Preview   # versão sem admin pra mexer na interface (rode com --demo)
```

A pasta `bat` tem a versão em script, pra quem prefere ler tudo num arquivo só.

## Privacidade

O app não coleta nem envia nenhum dado seu. A única conexão que ele faz é com o GitHub, pra baixar a fonte de emojis do projeto [samuelngs/apple-emoji-ttf](https://github.com/samuelngs/apple-emoji-ttf) (uma prévia de alguns emojis ao abrir e a fonte inteira quando você clica em Instalar).

## Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org) (pedido em análise).

- Autor, revisor e aprovador das versões: [omikeedev](https://github.com/omikeedev)
- Todo `.exe` publicado sai do GitHub Actions a partir deste repositório ([release.yml](.github/workflows/release.yml)).
- Pra desfazer, o próprio app tem o botão **Voltar pros emojis do Windows** (ou o `bat/Restaurar Emojis Windows.bat`).

## Créditos

- Fonte dos emojis: [samuelngs/apple-emoji-ttf](https://github.com/samuelngs/apple-emoji-ttf). O app baixa direto da página de releases desse projeto.
- O ícone e todo o código são deste projeto. Os emojis da Apple não vão dentro do `.exe`: são baixados na hora.
- Fonte da interface: [Poppins](https://fonts.google.com/specimen/Poppins) (SIL Open Font License).

Projeto independente, sem relação com a Apple. Os emojis da Apple são propriedade da Apple Inc.

Feito por [Mikeedev](https://www.mikeedev.com).
