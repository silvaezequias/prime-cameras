# Prime Câmeras

Câmeras Intelbras ao vivo e gravadas, com zoom, controle de velocidade e download em MP4.

## Instalação

Pelo **NextApps**, na categoria **Suporte e TI**. Sem ele, baixe o `.exe` da [última versão](https://github.com/silvaezequias/prime-cameras/releases/latest) e clique em **Instalar**.

- Não precisa de administrador. Para instalar sem janelas, use `/S`.
- No primeiro uso, clique em **Importar do SIM Next** e digite as senhas, ou em **Importar planilha** (veja abaixo).
- Para remover: **Configurações > Aplicativos > Prime Câmeras**. Os gravadores salvos e os vídeos são mantidos.

## Precisa de

- Windows 10 ou 11, 64 bits.
- **SIM Next instalado**: o app usa os componentes de rede, vídeo e Intelbras Cloud dele. Nada é copiado para cá.
- **Conversor DAV para MP4** (NextApps), para receber os trechos em MP4. Sem ele, ficam em `.dav`.

## Usar

| O quê | Como |
|---|---|
| Zoom | roda do mouse sobre a imagem, ou `+` `-` `0` |
| Focar uma área | arrastar sobre a imagem (com zoom, arrastar move; `Shift` ou botão direito marca de novo) |
| Guardar um enquadramento | **Posições** → salvar; volta com as teclas `1` a `9` |
| Ampliar uma câmera | dois cliques; `Esc` volta |
| Trocar a câmera de um quadro | arrastar da lista até ele |
| Gravações | `Espaço` pausa, `←` `→` 10 s, `↑` `↓` velocidade, `.` um quadro; roda na linha do tempo aproxima |
| Baixar em MP4 | **Baixar trecho**, ajustar as pontas, **Baixar MP4**. O andamento fica na barra lateral |

Na linha do tempo, cinza é gravação normal e preto (branco no tema escuro) é movimento ou alarme.

## Planilha de gravadores

Um `.xlsx` com uma linha por gravador e estes títulos, em qualquer ordem. Quem já estiver no app é atualizado.

| Título | Valor |
|---|---|
| Nome, Senha | obrigatórios |
| Conexão | `Intelbras Cloud` ou `IP` |
| ID (Cloud), IP | o que a conexão usar |
| Porta, Usuário | vazio usa `37777` e `admin` |
| Compatibilidade | `Sim` ou `Não` |

A planilha guarda as senhas abertas. Depois de importar, tire-a do computador.

## Dados

- `%LOCALAPPDATA%\PrimeCameras`: `config.json` e `log.txt`. Senhas cifradas pelo Windows, só para este usuário e computador.
- `Vídeos\Prime Câmeras` e `Imagens\Prime Câmeras`: trechos e fotos.
- Senha recusada não é repetida sozinha, para não bloquear a conta no gravador.

## Compilar

`powershell -ExecutionPolicy Bypass -File build.ps1` gera em `dist\` o programa e o instalador, com o compilador C# que já vem no Windows. Com `-Simula`, gera uma versão de teste que usa um `.dav` (variável `PRIMECAMERAS_SIMULA`) no lugar dos gravadores.

Para lançar uma versão: aumente `Version` em `src/AppInfo.cs`, compile, crie a release com a tag `vX.Y.Z` e anexe o `Prime-Cameras-Setup-X.Y.Z.exe`.
