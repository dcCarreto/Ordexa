# Ordexa privacy

*Last updated: 2026-11-30 · [Português abaixo](#privacidade-do-ordexa)*

**Short version: Ordexa works on your PC. It sends nothing about you or your files anywhere.**

## What Ordexa does with your files
Ordexa reads the names, sizes and dates of the files in the folders you add. It reads file contents only to show a
preview or to find duplicates, and does both on your PC. It changes or deletes a file only when you ask it to.

## What it keeps on your PC
Everything is stored in `%LocalAppData%\Ordexa` and never leaves your PC:

| File | What it holds |
|---|---|
| `settings.json` | Your folders, destinations, rules and preferences |
| `history.json` | The operations you made (file paths before and after), so you can undo them |
| `log.txt` | Technical error details (these can include file paths), only for you to send if you ask for help |
| `WebView2\` | Working files of the SVG preview |
| `Updates\` | A downloaded new version, until it is installed |

Settings → **Open folder** shows this folder. When you uninstall Ordexa, it asks whether to remove it.

## The only internet access: update checks
Once a day, Ordexa asks GitHub whether there is a new version of Ordexa, and downloads it from GitHub if there is.
GitHub sees what any website sees (your IP address) and that the request comes from Ordexa and which version.
Nothing else is sent: no account, no identifier, no file names, no usage data.
GitHub's own privacy statement covers this request: <https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement>.

You can turn this off in Settings (**Look for new versions automatically**). Then Ordexa makes no internet
connections at all.

## What Ordexa does not do
- No telemetry, analytics, usage statistics or crash reports.
- No account, no ads, no data sold or shared.

## Windows components
Previews use components that come with Windows (the Office, PDF and media previewers, and Microsoft Edge WebView2
for SVG). Ordexa blocks the SVG preview from loading anything from the internet. These components follow Windows'
own privacy settings and Microsoft's privacy statement.

## Questions
Open an issue on Ordexa's GitHub page.

---

# Privacidade do Ordexa

*Atualizado em 30/11/2026*

**Resumindo: o Ordexa trabalha no seu PC. Ele não envia nada sobre você ou seus arquivos para lugar nenhum.**

## O que o Ordexa faz com seus arquivos
O Ordexa lê o nome, o tamanho e as datas dos arquivos nas pastas que você adiciona. Ele lê o conteúdo apenas para
mostrar a prévia ou encontrar duplicados, e faz as duas coisas no seu PC. Ele só altera ou exclui um arquivo quando
você pede.

## O que fica guardado no seu PC
Tudo fica em `%LocalAppData%\Ordexa` e nunca sai do seu PC:

| Arquivo | O que guarda |
|---|---|
| `settings.json` | Suas pastas, destinos, regras e preferências |
| `history.json` | As operações que você fez (caminhos antes e depois), para poder desfazê-las |
| `log.txt` | Detalhes técnicos de erros (podem conter caminhos de arquivos), só para você enviar se pedir ajuda |
| `WebView2\` | Arquivos de trabalho da prévia de SVG |
| `Updates\` | Uma versão nova baixada, até ser instalada |

Em Configurações → **Abrir pasta** você vê essa pasta. Ao desinstalar o Ordexa, ele pergunta se deve apagá-la.

## O único acesso à internet: procurar atualizações
Uma vez por dia, o Ordexa pergunta ao GitHub se há uma versão nova do Ordexa e, se houver, baixa do GitHub.
O GitHub vê o que qualquer site vê (seu endereço IP), além de saber que o pedido vem do Ordexa e de qual versão.
Mais nada é enviado: nenhuma conta, nenhum identificador, nenhum nome de arquivo, nenhum dado de uso.
Esse pedido segue a declaração de privacidade do próprio GitHub: <https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement>.

Você pode desligar isso em Configurações (**Procurar novas versões automaticamente**). Assim o Ordexa não faz nenhuma
conexão com a internet.

## O que o Ordexa não faz
- Nenhuma telemetria, análise de uso, estatística ou relatório de falhas.
- Nenhuma conta, nenhum anúncio, nenhum dado vendido ou compartilhado.

## Componentes do Windows
As prévias usam componentes que vêm com o Windows (os visualizadores do Office, de PDF e de mídia, e o Microsoft Edge
WebView2 para SVG). O Ordexa impede que a prévia de SVG carregue qualquer coisa da internet. Esses componentes
seguem as configurações de privacidade do Windows e a declaração de privacidade da Microsoft.

## Dúvidas
Abra uma issue na página do Ordexa no GitHub.
