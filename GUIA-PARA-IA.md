# Guia para a IA instalar e adaptar o gerador de etiquetas

## Pedido para colar na sua IA

> Leia este arquivo e o README inteiro. Instale e execute o projeto neste computador. Use uma pasta e um ambiente Python próprios. Primeiro rode a demonstração e os testes sem credenciais. Depois me ajude a cadastrar minhas cópias dos modelos no Canva. Pergunte minhas medidas, a largura útil da plotter e a composição dos kits antes de mudar a produção. Faça as alterações necessárias no C# e no Python, preserve a aprovação dos cinco formatos e confira se impressão e faca continuam alinhadas. Não use credenciais de outra pessoa, não publique meus pedidos e não envie trabalhos às máquinas.

## 1. Entenda o produto antes de alterar

O cliente escolhe um código do catálogo. O operador informa nome e turma. Cada tema tem cinco bases editáveis, uma para cada proporção. O Canva personaliza uma cópia de cada base usando campos de dados. O aplicativo baixa os PNGs, permite editar e atualizar cada modelo e mostra os cinco juntos para conferência.

Somente depois da aprovação dos cinco modelos o sistema gera a grade. A mesma lista de posições alimenta impressão e faca. Cada tamanho forma um lote separado. O kit é salvo com hashes e um manifesto que permite verificar o pareamento dos arquivos.

Não gere todos os temas antecipadamente. Prepare um tema quando ele for pedido; guarde seus cinco links e reutilize a base nos próximos pedidos.

## 2. Instalação em Windows

Instale pelos fornecedores oficiais:

- [Git para Windows](https://git-scm.com/download/win).
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). O SDK é necessário para compilar; apenas o runtime não basta.
- [Python](https://www.python.org/downloads/windows/), versão 3.12 ou superior, com `python` disponível no PATH.

Depois de clonar o repositório, execute:

```powershell
.\setup.ps1
.\run.ps1
```

O `setup.ps1` cria `.venv`, instala Pillow e ReportLab e compila o WPF. O `run.ps1` aponta `SCHOOL_PYTHON` para esse ambiente. A instalação não precisa de serviços, banco SQL, Shopee, AWS ou uma cópia do sistema de gestão.

Se `python` abrir a Microsoft Store, corrija o PATH/alias do Python instalado. Se a política bloquear um script, leia o arquivo e use `Unblock-File .\setup.ps1` e `Unblock-File .\run.ps1`; não desative proteções do computador inteiro.

## 3. Faça uma prova sem Canva e sem OpenAI

```powershell
.venv\Scripts\python.exe scripts\create_demo.py artifacts\demo
$env:SCHOOL_PYTHON = (Resolve-Path .venv\Scripts\python.exe).Path
dotnet run --project tests\EtiquetasEscolares.Smoke.csproj -c Release -- artifacts\demo
```

O teste usa o código CF04 apenas para exercitar o fluxo de catálogo. As artes da prova são geométricas e próprias; não são o tema do acervo. Os resultados ficam em `artifacts/demo`, ignorado pelo Git.

Para usar somente o gerador Python:

```powershell
.venv\Scripts\python.exe generator\school_labels.py artifacts\demo\pedido.json artifacts\demo\saida-cli
```

O JSON contém nome, turma, kit, caminhos dos cinco PNGs e hashes SHA-256. Os PNGs já precisam conter os textos aprovados. O fechamento não escreve o nome novamente sobre a arte.

## 4. Links de origem e código dos temas

- [Canva feminino](https://www.canva.com/design/DAHd_WNCVXA/-Di2FnOqPMR5XWhQQiocCw/edit): CF01 a CF48.
- [Canva masculino](https://www.canva.com/design/DAHd_Wan0_s/Q5pyheQiSmWHh9XS4W7HPA/edit): CM01 a CM35.
- [Drive complementar](https://drive.google.com/drive/folders/1ZCO6cl2eywfwC5JUDoQiId2mJqCVsK0q).

O número do código corresponde à página no arquivo de origem. Não confunda essa página com a página do PDF de catálogo para clientes, que reúne várias miniaturas.

Use arquivos aos quais a sua conta tenha acesso. Se um link não abrir, peça acesso ao proprietário ou substitua por um acervo próprio. Não trate um link do editor como link universal de template. Não altere o arquivo de origem de outra pessoa: faça uma cópia.

O índice está em `assets/school-catalog/canva-index.json`. Cada entrada usa `code`, `title`, `collection`, `theme`, `canvaUrl` e `sourcePage`. Também pode ter `modelUrls` com as cinco bases. O cadastro feito pela interface tem prioridade sobre esses links.

## 5. Prepare os cinco modelos de um tema

No Canva, copie somente a página do tema escolhido. Crie uma base de uma página para cada formato. Preserve fontes, desenhos e composição, ajustando o encaixe em cada proporção. Um recorte automático não garante legibilidade nem mantém todo o texto dentro da faca.

Medidas atuais do catálogo:

| Campo interno | Uso | Medida física | PNG aproximado a 300 dpi |
|---|---|---|---|
| grande | Caderno e agenda | 7 × 4 cm | 827 × 472 px |
| media | Estojo e régua | 5 × 2 cm | 591 × 236 px |
| redonda | Potes e tampas | Ø 3,5 cm | 413 × 413 px |
| fina | Canetas e marcadores | 4 × 1,2 cm | 472 × 142 px |
| mini | Lápis e lápis de cor | 2,5 × 1 cm | 295 × 118 px |

Na redonda, deixe todo o conteúdo essencial dentro do círculo. Nas estreitas, reduza a composição e a quantidade de linhas quando necessário; não entregue nome ilegível só para conservar elementos decorativos.

O Canva mantém a fonte do texto editável na exportação. Fontes comerciais não estão incluídas no repositório. O usuário precisa ter acesso à fonte pela conta Canva ou instalá-la com a licença correspondente quando usar composição local.

### Configure os campos de dados

No editor Canva: **Apps → Criar em lote → Rótulos**. Selecione o texto correto, use **Campo de dados**, adicione o nome do campo e salve os rótulos.

O aplicativo reconhece:

- `NOME`: nome completo numa única caixa.
- `NOME_CURTO`: nome curto para o modelo pequeno.
- `PRIMEIRO_NOME` e `SOBRENOME`: primeira palavra e o restante do nome em caixas separadas.
- `TURMA` ou `ANO`: turma/ano informado pelo operador.

Use `NOME` quando precisar controlar a quebra do nome inteiro. Não associe `TURMA` à caixa do sobrenome. Confira cada rótulo selecionando a caixa e depois consulte o dataset pela integração. Uma configuração visível no editor não basta como prova de que o dataset está correto.

Depois de salvar, cadastre os cinco URLs em **Cadastrar modelos do tema**. O aplicativo valida formato dos links; a geração valida se os campos existem. O cadastro local fica em `data/montagem-avulsa/canva-modelos/CODIGO.json` dentro da pasta de dados do aplicativo.

## 6. Configure sua própria integração Canva

Crie uma integração em [Canva Developers](https://www.canva.com/developers/). Configure exatamente:

```text
Redirect URI: http://127.0.0.1:38148/canva/
Scopes: design:content:read design:content:write design:meta:read
```

No aplicativo, selecione um tema e abra **Conectar Canva**. Informe o Client ID e o Client Secret da sua integração e conclua a autorização na sua conta. Se a integração estiver em desenvolvimento, confira quais usuários o Canva permite autorizar nela.

Não há uma integração compartilhada pronta para qualquer pessoa. Nenhum Client Secret, token ou sessão do autor acompanha o projeto. Se a conta não tiver acesso à API de personalização, use a importação manual dos PNGs.

O cliente faz estas operações oficiais:

1. `GET /rest/v1/designs/{id}/dataset` para conferir os campos.
2. `POST /rest/v1/autofills` com `type=create_from_design` para criar uma cópia preenchida.
3. Consulta do job até concluir.
4. `POST /rest/v1/exports` e consulta do job para baixar o PNG da primeira página.

Referências: [configurar os campos](https://www.canva.com/en_gb/help/autofill/), [Autofill](https://www.canva.dev/docs/apps/rest-apis/autofill-guide/) e [dataset de um design](https://www.canva.dev/docs/apps/rest-apis/reference/designs/get-design-dataset/). Antes de adaptar permissões ou endpoints, confira a documentação atual da Canva e a resposta real da conta.

## 7. Rotina do operador

1. Escolha o kit 50, 100 ou 200.
2. Digite o código e clique em **Selecionar**.
3. Informe nome, nome curto se necessário e turma.
4. Clique em **Personalizar os 5 modelos no Canva**. O fluxo pode ser retomado depois de uma interrupção, preservando os formatos concluídos.
5. Confira os cinco. Clicar numa etiqueta seleciona aquele formato e o destaca.
6. Para corrigir a base dos próximos pedidos, use **Editar modelo do tema no Canva**. Para corrigir só aquele aluno, use **Editar arte deste aluno no Canva**.
7. Aguarde o Canva salvar. Use **Atualizar do Canva** para baixar novamente a cópia do aluno selecionada. A atualização exige nova aprovação do conjunto.
8. Use **Print para os pais** para salvar um JPEG com os cinco modelos. O aplicativo não envia mensagens.
9. Após a aprovação do cliente, clique em **Aprovar os 5 modelos** e **Montar grade e faca**.
10. Confira a impressão e a faca, marque a conferência e salve o kit.

Alterar a base de um tema não atualiza silenciosamente pedidos já gerados. Crie novas cópias ou importe os modelos corrigidos. O botão de atualização trabalha com a cópia vinculada ao aluno.

### Importação manual

Exporte PNGs personalizados do Canva para uma pasta com estes nomes:

```text
caderno.png
estojo.png
potes.png
canetas.png
lapis.png
```

Use **Importar 5 PNGs do Canva**. Para trocar somente um formato, selecione-o e use **Importar PNG deste formato**. Não envie uma cartela inteira quando o aplicativo espera uma única etiqueta.

## 8. Onde alterar medidas e quantidades

As medidas e quantidades desta versão são regras do código. Ainda não existe uma tela de configuração completa para outra gráfica. A IA deve alterar os pontos abaixo de forma consistente e repetir os testes.

| Alteração | Arquivos e pontos principais |
|---|---|
| Dimensões físicas e quantidade base | `generator/school_labels.py`: `KINDS`, `KIND_MAP` e `CATALOG_KINDS` |
| Limite da folha, margens e intervalos | `generator/school_labels.py`: `PAGE_W`, `PAGE_H`, `EDGE`, `LABEL_GAP`, `GROUP_GAP` e `placements()` |
| Nomes na interface e dimensões do modelo | `src/EtiquetasEscolares/SchoolLabelsAi.cs`: `SchoolLabelFormats.All` e `CatalogLabel()` |
| Validação/normalização dos PNGs Canva | `SchoolLabelsView.Canva.cs`: `WriteCanvaModel()`, inclusive a altura especial de `fina` e `mini` |
| Resumo das quantidades | `SchoolLabelsView.xaml.cs`: `UpdateComposition()` |
| Quantidades de kits oferecidas | `SchoolLabelsView.xaml`, `SelectedKit`, `Drafts.cs` e validação de `kit` em Python |
| Limites conferidos após gerar | `SchoolLabelsView.xaml.cs`: `Verify()` |
| Marcas de registro e contornos | `generator/registration_plan.py` e `generator/school_native_cut.py` |
| Exemplos e teste | `scripts/create_demo.py` e `tests/Program.cs` |

As quantidades atuais são múltiplos do kit base de 50. Se mudar a distribuição base, a soma precisa continuar 50 para conservar a regra dos três kits. Se quiser kits de outros totais ou proporções independentes, substitua o fator `kit/50` por uma tabela explícita e atualize validação, interface, rascunho e manifesto. Não altere só o texto do botão.

Há dois caminhos de medida: o catálogo usa `fina=12 mm` e `mini=10 mm`; o legado de IA avulsa usa 8 mm nas duas. Se a nova gráfica quiser um padrão único, unifique os dois conjuntos no Python, nos rótulos C# e em `WriteCanvaModel()`.

Regra de conversão: `pixels = round(mm × 300 / 25.4)`. O tamanho real vem do PDF e das dimensões declaradas, não do zoom da prévia.

O papel pode ser mais largo que a área de corte da máquina. Aproveite o rolo no RIP por repetição dos trabalhos quando fizer sentido, sem aumentar a folha de corte além da largura útil. A versão atual gera uma folha compacta por kit; não faz nesting global entre pedidos.

## 9. Arquivos produzidos e SignMaster

- `impressao-escolar.pdf`: impressão com marcas de registro.
- `faca-escolar.pdf`: contornos vetoriais e marcas para conferência.
- `faca-escolar-signmaster.plt`: arquivo para **importar no SignMaster**.
- `faca-escolar.Cut`: trabalho serializado para o **Vinyl Spooler** compatível, não para o seletor de importação comum do SignMaster.
- `manifest.json`: quantidades, medidas, hashes e informações de registro.

O `.Cut` foi construído a partir de um formato observado, não de um SDK oficial da máquina. Não prometa compatibilidade com qualquer versão ou equipamento. O manifesto mantém `native_opening_verified=false` e `physical_cut_verified=false` até existir uma prova específica.

Abra/imprima em escala 100%, sem ajustar à página. Antes de vender, confira a distância entre marcas, a escala com régua e o meio-corte numa amostra. As marcas desta versão seguem o gabarito C24/L9 observado no ambiente de origem. Outra máquina pode exigir um gerador de registro diferente. Não troque só os desenhos das marcas se o software de leitura exigir outra geometria.

## 10. IA de imagem opcional

O fluxo Canva/importação não exige OpenAI. Para adaptar uma imagem avulsa, abra **Configurar IA**, informe sua própria chave, escolha um modelo de imagem permitido na sua conta e habilite a geração.

O cliente usa `POST https://api.openai.com/v1/images/edits`, envia a referência e recebe PNG. O modelo padrão da extração é `gpt-image-1`; confirme a disponibilidade na conta e as dimensões aceitas antes de usar outro modelo. Cada geração pode ser cobrada pela API. Uma assinatura do ChatGPT não configura automaticamente a cobrança da API.

O nome já deve estar na referência para o fluxo de imagem avulsa. Esse caminho não substitui os campos de dados do Canva. Texto gerado por IA precisa de conferência letra por letra. A versão extraída compila com essa integração, mas o teste automático não chama a API paga.

## 11. Segurança, armazenamento e limites da entrega

O app e a prova usam dados próprios, separados do sistema de gestão. O diretório de dados fica em `%LOCALAPPDATA%\EtiquetasEscolares\data`. A conexão Canva fica ao lado, protegida por DPAPI. Um arquivo protegido de outro usuário Windows não serve como credencial portátil.

Não publique `.dat`, `.env`, senhas, tokens, certificados, nomes de crianças reais ou seus PDFs de produção. O `.gitignore` evita os diretórios mais comuns, mas não substitui a revisão do que será enviado.

O projeto público inclui o sistema de etiquetas e links para os acervos. Não inclui conta Canva, fontes comerciais, licenças de personagens, artes do Drive, bancos de clientes ou instaladores de SignMaster/Flexi. Não existe sincronização permanente por webhook do Canva; o operador usa **Atualizar do Canva**.

O CM04 estava com os links em preparação e campos de dados inconsistentes na origem durante a extração. Não copie esses vínculos como se fossem modelos validados. Prepare e confira o dataset nas suas próprias cópias.

## 12. Checklist para concluir uma adaptação

- Compilar sem depender da pasta do projeto original.
- Gerar e importar os cinco modelos nas dimensões da nova gráfica.
- Conferir nome com acentos, nome longo e turma vazia.
- Testar seleção por clique e JPEG com os cinco formatos sem cortes.
- Alterar um formato e comprovar que a aprovação anterior foi invalidada.
- Testar os kits de cada quantidade com soma e distribuição exatas.
- Conferir tamanho do PDF e alinhamento entre a impressão e a faca.
- Abrir o PLT no SignMaster de destino e testar o `.Cut` apenas no spooler compatível.
- Fazer uma amostra física com o operador antes da tiragem.

Entregue o caminho do executável, dos arquivos de prova e das configurações alteradas. Informe exatamente quais testes passaram e o que ainda depende da máquina ou da conta do usuário.
