# Validação da extração

O aplicativo separado compilou em Windows com .NET 10, sem referência ao projeto ou ao banco de gestão. A prova funcional usou artes geométricas próprias com o texto fictício `ALUNO EXEMPLO`.

Foram verificadas 14 condições: seleção do catálogo sem arquivos privados, importação dos cinco PNGs, seleção por clique, JPEG de 1800 × 1960 pixels, prévias de impressão e faca para kits 50/100/200, salvamento dos três conjuntos, soma das quantidades, largura máxima de 540 mm e ausência de comandos enviados a máquinas.

Os arquivos PDF, PLT, `.Cut` e manifestos foram gerados localmente. A prova não autoriza uma tiragem e não substitui o teste na plotter do destinatário.

O teste não usou credenciais Canva ou OpenAI, nem fez chamadas pagas. As integrações precisam ser configuradas e verificadas na conta do destinatário. O CM04 em preparação no ambiente de origem não integra a lista de modelos validados deste pacote.

Para repetir, siga os comandos do README. A configuração do CI executa a mesma prova em Windows.
