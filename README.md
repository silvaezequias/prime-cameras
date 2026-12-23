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
| Baixar em MP4 | **Baixar**, ajustar as pontas, **Baixar MP4**. O andamento fica na barra lateral |

Na linha do tempo, cinza é gravação normal e preto (branco no tema escuro) é movimento ou alarme.

### Várias câmeras no mesmo horário

Em **Gravações**, use **Várias câmeras** (a grade ao vivo ou um gravador inteiro) ou o **+** ao lado de cada câmera na lista. Até 16 de cada vez. Clique na data para escolher o dia e o horário.

| O quê | Como |
|---|---|
| Mexer em todas | é o padrão: horário, velocidade, pausa e download valem para todas |
| Mexer só em uma | clicar no nome dela, na faixa dela ou na imagem |
| Somar ou tirar da seleção | `Shift` + clique |
| Voltar a todas | **Selecionar todas** ou `Ctrl+A` |
| Juntar de novo no mesmo horário | **Igualar horários** |
| Tirar uma câmera da tela | **×** ao lado do nome, ou `Delete` |

### Buscar pessoas e objetos

Em **Gravações**, clique em **Buscar** (ou `B`) e:

| Para saber | Como |
|---|---|
| Onde uma pessoa andou | clicar nela, escolher câmeras e período |
| Quem deixou ou levou algo | arrastar em volta do objeto e escolher **Quem deixou** ou **Quem levou** |

- O resultado é uma lista de prováveis, com foto, câmera e horário. Clicar leva as câmeras da tela para o momento.
- **É a pessoa** e **Não é** melhoram a lista na hora.
- A comparação usa roupa, corpo e cores, não o rosto. Uniformes iguais confundem: confira sempre a imagem.
- Tudo roda no computador, com o motor de IA do Windows 10 (1809) ou 11. Nada é enviado nem guardado; a busca some ao fechar.

Limites para não travar o computador:

| Modo | Uma imagem a cada | Alvo de processador | Horas de vídeo por busca |
|---|---|---|---|
| Leve | 6 s | 40% | 6 |
| Normal | 4 s | 65% | 24 |
| Rápido | 2 s | 92% | 48 |

O app mede o computador, sugere o modo e bloqueia o que ele não aguenta. Uma busca por vez, em prioridade mínima, mais lenta quando outros programas precisam do processador e parada quando falta memória. Na bateria usa o alvo do Leve.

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

## Licenças de terceiros

As redes em `modelos\` são YOLOX-Nano (Apache 2.0) e OSNet-AIN (MIT). Textos em `modelos\licencas.txt`.

## Compilar

`powershell -ExecutionPolicy Bypass -File build.ps1` gera em `dist\` o programa e o instalador, com o compilador C# que já vem no Windows. Com `-Simula`, gera uma versão de teste que usa um `.dav` (variável `PRIMECAMERAS_SIMULA`) no lugar dos gravadores.

Para lançar uma versão: aumente `Version` em `src/AppInfo.cs`, compile, crie a release com a tag `vX.Y.Z` e anexe o `Prime-Cameras-Setup-X.Y.Z.exe`.
