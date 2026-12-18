# Etiquetas Escolares

Aplicativo Windows para personalizar cinco formatos de etiqueta, conferir as artes e fechar kits de 50, 100 ou 200 unidades. Projeto separado do sistema de gestão usado na gráfica.

O fluxo principal usa modelos editáveis do Canva. Você escolhe o código, informa nome e turma, gera as cinco cópias e aprova a prévia. Depois o aplicativo monta lotes separados por tamanho e exporta os arquivos de impressão e corte.

## Comece aqui

Se outra pessoa ou uma IA vai instalar e adaptar o projeto, entregue o arquivo **[GUIA-PARA-IA.md](GUIA-PARA-IA.md)**. Ele reúne instalação, configuração do Canva, rotina de uso, medidas, quantidades e testes.

Requisitos: Windows 10/11 de 64 bits, .NET 10 SDK, Python 3.12 ou superior e Git. O Canva e a API de imagens são opcionais para o fluxo de importação manual.

```powershell
git clone https://github.com/brenonery1234/etiquetas-escolares.git
cd etiquetas-escolares
.\setup.ps1
.\run.ps1
```

Se o PowerShell bloquear scripts baixados, revise os arquivos e libere apenas os scripts deste projeto com `Unblock-File`. Não é necessário desativar a política do computador.

## O que está incluído

- Cadastro por código de tema e links dos cinco modelos do Canva.
- Nome, nome curto e turma; personalização por campos de dados do Canva.
- Importação manual de cinco PNGs ou de um formato corrigido.
- Edição da base do tema e da cópia de um aluno; atualização do PNG salvo no Canva.
- Prévia com clique para selecionar o formato e destaque visual.
- Botão **Print para os pais**, que salva um JPEG com os cinco modelos.
- Aprovação humana, rascunhos locais e verificação de hashes dos arquivos.
- Grade compacta com cinco lotes e intervalo entre os tamanhos.
- PDF de impressão, PDF da faca, PLT para importar no SignMaster, `.Cut` para o Vinyl Spooler e manifesto de conferência.
- Gerador Python utilizável sem a interface Windows.

Nenhum comando envia trabalho para impressora ou plotter. O operador abre os arquivos no software da máquina e faz o teste físico.

## Kits e medidas atuais

Medidas em centímetros, no fluxo de catálogo/Canva:

| Formato | Código interno | Medida | Kit 50 | Kit 100 | Kit 200 |
|---|---|---|---:|---:|---:|
| Caderno e agenda | `grande` | 7 × 4 | 4 | 8 | 16 |
| Estojo e régua | `media` | 5 × 2 | 8 | 16 | 32 |
| Potes e tampas | `redonda` | Ø 3,5 | 4 | 8 | 16 |
| Canetas e marcadores | `fina` | 4 × 1,2 | 14 | 28 | 56 |
| Lápis e lápis de cor | `mini` | 2,5 × 1 | 20 | 40 | 80 |
| **Total** | | | **50** | **100** | **200** |

A folha usa até **54 cm de largura**, incluindo as margens do gabarito. Ela cresce só o necessário para o kit, sem forçar um PDF de 1,20 m. O limite de altura atual é 1 m. A separação entre lotes é de 8 mm e entre etiquetas, de 2 mm.

O fluxo legado de uma arte avulsa com IA ainda usa 0,8 cm de altura em `fina` e `mini`. Essa diferença está documentada no guia para a pessoa adaptar os dois caminhos juntos.

## Canva e acervo

- [Catálogo feminino, origem CF01 a CF48](https://www.canva.com/design/DAHd_WNCVXA/-Di2FnOqPMR5XWhQQiocCw/edit)
- [Catálogo masculino, origem CM01 a CM35](https://www.canva.com/design/DAHd_Wan0_s/Q5pyheQiSmWHh9XS4W7HPA/edit)
- [Acervo complementar no Drive](https://drive.google.com/drive/folders/1ZCO6cl2eywfwC5JUDoQiId2mJqCVsK0q)

Os links não concedem acesso aos arquivos nem licença de redistribuição. Use sua conta com permissão, faça cópias dos modelos e preserve o original. A versão pública inclui o índice de códigos e uma referência genérica, sem baixar ou publicar personagens, fontes comerciais e artes do acervo.

Ter um código no catálogo não significa ter cinco modelos prontos. Cada tema precisa de cinco links e campos válidos para a personalização automática. O CM04 estava em preparação na extração; não foi incluído como modelo validado.

## Prova local sem credenciais

```powershell
.venv\Scripts\python.exe scripts\create_demo.py artifacts\demo
$env:SCHOOL_PYTHON = (Resolve-Path .venv\Scripts\python.exe).Path
dotnet run --project tests\EtiquetasEscolares.Smoke.csproj -c Release -- artifacts\demo
```

O teste usa artes geométricas próprias e o nome fictício `ALUNO EXEMPLO`. Verifica importação, clique na prévia, JPEG para aprovação e os três kits, sem chamar APIs nem acessar os dados da gráfica. Veja [VALIDACAO.md](VALIDACAO.md).

## Estrutura

```text
src/EtiquetasEscolares/    interface WPF e integrações Canva/OpenAI
generator/                composição, aproveitamento, PDFs e contornos
assets/school-catalog/    índice de códigos, URLs e referência genérica
scripts/create_demo.py    exemplos sem personagens ou dados reais
tests/                    prova funcional do aplicativo separado
GUIA-PARA-IA.md            instalação e adaptação assistida
```

Os namespaces `CentralProducao` foram mantidos para preservar a origem do código, mas este projeto não referencia o repositório anterior, banco de pedidos, lojas, AWS ou serviços de atendimento.

## Credenciais e dados

O aplicativo grava seus dados em `%LOCALAPPDATA%\EtiquetasEscolares\data`. A conexão Canva fica em `%LOCALAPPDATA%\EtiquetasEscolares\canva-etiquetas.dat`. Chaves e tokens são protegidos por DPAPI no usuário atual do Windows. Cada instalação usa suas próprias credenciais.

Dados de clientes, rascunhos, PDFs de produção, chaves e tokens não fazem parte deste repositório. Não copie o diretório de dados para o GitHub.

Os avisos de terceiros do PDFium estão em `src/EtiquetasEscolares/Assets/Pdfium`. A presença de links para acervos não transfere direitos sobre suas artes ou fontes.
