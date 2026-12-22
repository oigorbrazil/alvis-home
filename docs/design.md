# Alvis Home: desenho

Data: 21/12/2026. Aprovado na conversa: **app novo com o motor do Alvis** e **liberar uma vez** no aparelho que será visto.

## Para que serve

Uma "casa" com os aparelhos da pessoa. Quem entra com a conta Alvis vê os próprios aparelhos em um painel, abre a tela de um PC ou do celular e manda arquivos arrastando para o cartão.

## O que a primeira versão faz

- Painel com barra lateral, busca, "Este aparelho", abas Todos, Favoritos, Recentes e Na rede, e grade ou lista de cartões.
- Ver a tela de PCs Windows com o Alvis Home aberto na mesma conta.
- Ver a tela do Android pelo app Alvis atual, sem mudar o app do celular.
- Enviar arquivos e pastas para um PC, pelo cartão ou pelo menu.
- Conexão direta na rede local. Sem caminho direto, usa o Supabase Realtime, com qualidade menor.
- Mouse e teclado opcionais e desligados no início. Desde a 1.4, vêm ligados; quem é visto ainda pode desligar.

## O que fica de fora

Mac, áudio, área de transferência, navegar nas pastas do outro PC e enviar arquivos ao Android. O app Alvis (`apps/alvis`) não é alterado.

## Caminhos avaliados

| Caminho | A favor | Contra |
| --- | --- | --- |
| **App novo, motor do Alvis** (escolhido) | Mesma conta e mesmo visual, já fala com o Android, código próprio | A conexão direta precisa ser escrita |
| Adaptar o RustDesk | Vídeo muito maduro | AGPL-3.0, conta e servidor próprios, interface em Flutter |
| Adaptar o LocalSend | Apache-2.0, transferência pronta | Não tem tela, conta nem conexão fora da rede local |

## O que veio dos dois projetos

Ideias observadas no código e nos binários instalados. Nenhum código foi copiado.

- **RustDesk:** o servidor só apresenta os aparelhos. A conexão direta é tentada em paralelo com prazo curto e o repasse fica de reserva. A qualidade acompanha o atraso.
- **LocalSend:** os arquivos vão de um aparelho ao outro sem passar por servidor. O destino aceita antes, cada arquivo tem conferência e a gravação usa um nome temporário.

## Partes

- `core`: conta, aparelhos, criptografia, sinais, conexões, permissões, tela e arquivos. Não conhece a interface.
- `app`: interface WPF.
- `tests`: executável de testes com um Supabase falso em `127.0.0.1`.

Tudo em C# e .NET 10, sem pacotes externos. O resultado é um único `AlvisHome.exe`.

## Conta

- O Home usa a sessão que o Alvis já guarda neste PC (`~/.alvis/opus-account/sessao.key`, DPAPI). A renovação usa a mesma trava (`turn.sqlite3`), porque o serviço cancela um token renovado duas vezes.
- Sem sessão, o Home oferece os logins do serviço: Google e outros no navegador, ou código por e-mail.
- Sair no Home também sai no Alvis deste PC. A tela avisa antes.

## Aparelhos

- O Home cria a própria linha em `devices`, com identificador e chave P-256 próprios. A linha do Alvis não muda.
- `system` = `Windows Home|auto|op1|<chave pública>`. O Android reconhece esse formato. O Alvis do PC ignora a linha na lista de computadores.
- O Alvis Home do celular usa `Android Home|op1|<chave pública>`. Não usa o prefixo `Android|op1|` porque o Alvis do PC o trataria como um segundo celular com Alvis. Quando os dois apps estão no mesmo celular, o painel mostra um cartão só, o do Alvis, que é o que mostra a tela.
- Disponível: `seen_at` com menos de 75 s. O sinal sai a cada 30 s.
- Se a linha for apagada em outro aparelho, o Home para de atender e oferece conectar de novo.
- **Na rede:** os aparelhos trocam, cifrado, um resumo do endereço físico do roteador. Resumos iguais indicam a mesma rede. Isso dispensa multicast e a pergunta do firewall na abertura.

## Segurança

1. Uma chave por aparelho. A mensagem inicial é cifrada com ECDH entre as chaves fixas, com horário e número único contra repetição.
2. A chave da sessão junta ECDH temporário e fixo (HKDF-SHA-256). O conteúdo usa AES-256-GCM com contador por direção.
3. Quem é visto guarda a permissão neste PC, presa à conta, ao aparelho e à chave pública dele. Entrar na conta não dá acesso a nenhuma tela.
4. Quem vê guarda a chave do outro PC no primeiro uso. Se ela mudar, a conexão para e a pessoa decide.
5. Enquanto alguém vê, uma barra fica sobre as outras janelas com o nome e o botão Parar. Nenhuma imagem é lida antes de a barra aparecer. Bloquear o Windows encerra.
6. As portas só ficam abertas enquanto uma conexão autorizada está sendo feita. Quem se conecta prova a chave da sessão antes de qualquer dado.
7. Arquivos: caminhos conferidos (saída da pasta, nomes reservados, `:`), gravação em `.alvis-part`, SHA-256 e publicação sem substituir.

## Conexão

1. O visualizador manda `hello` com chave temporária e endereços locais.
2. O outro PC confere a permissão. Se faltar, responde `wait` e pergunta à pessoa, por até 60 s.
3. Com o `welcome`, os dois lados escutam em uma porta livre e discam ao mesmo tempo. Basta que o firewall de um deles aceite.
4. O visualizador escolhe a primeira conexão válida. Depois de 2,5 s sem nenhuma, os dois passam para o canal da internet.

## Visual

Mesmos tokens, fonte Inter, ícones, barra de título de 44 px, barra lateral de 56 px e raios do Alvis (`apps/alvis/DESIGN.md`). O app não tem cor própria. Verde aparece só no ponto de disponível.

O logo é o boneco do Alvis segurando uma casinha de telhado laranja. No ícone, ele fica sobre grafite, como a marca do Alvis; dentro do app, sem fundo. A barra de menus do Mac usa só a silhueta.

## O app Android

Pacote `app.alvis.home`, separado do Alvis. Só pede: vê a tela dos PCs e envia arquivos. Fala o mesmo protocolo do Windows, sem versão própria.

- **Sessão e chaves:** ficam no aparelho, cifradas por uma chave do Android Keystore. Sem cópia de segurança.
- **Teclado:** as letras vão prontas (comando 11, uma unidade UTF-16), então acentos não dependem do teclado do PC. Atalhos com Ctrl, Alt e Shift vão como teclas.
- **Toque:** o gesto de dois dedos decide uma vez se é rolagem ou aproximação. Aproximar não envia nada ao PC.
- **Compartilhar:** só aceita endereços `content://`. Um caminho direto poderia apontar para os dados do próprio app.
- **Segundo plano:** o app sai da casa 20 s depois de deixar a tela, a menos que haja um envio, que segue em um serviço com notificação.
- **Conferência:** um APK de teste obedece a um roteiro do PC, com serviço falso. As classes dele não entram no APK normal.

## Fluidez e cursor (1.3)

Medido em um PC com tela 1920 × 1080: cada quadro levava 67 ms, um depois do outro, e quase tudo era ler (39 ms) e reduzir (19 ms) a tela.

- **Ler no Windows:** Desktop Duplication. Em notebooks com duas placas de vídeo ela costuma ser recusada; aí entra o Windows Graphics Capture, só no Windows 11, onde ele dispensa a borda amarela. A cópia comum do GDI fica de reserva. A leitura caiu para cerca de 1 ms.
- **Ler no Mac:** SCStream, que manda a tela a cada mudança. Uma foto por quadro fica de reserva.
- **Reduzir:** média por área em paralelo, feita no próprio app. Cerca de 2 ms.
- **Dois pedidos abertos:** enquanto um quadro viaja, o próximo é preparado. As versões até a 1.2 aceitam os pedidos assim, mas guardam um só.
- **Tela parada:** a resposta espera a próxima mudança, então nada é enviado à toa e a mudança sai na hora.
- **Escolha de FPS:** 0 (automático), 15, 30, 60 e 120, guardada em cada aparelho que vê. O automático usa 60 na rede local e 10 pela internet, onde o máximo é 15.
- **Cursor por fora da imagem:** quem vê pede com um quinto byte no pedido de quadro. O lugar e o desenho do cursor vão em registros próprios (tipo 13), que as versões antigas ignoram. Para quem não pede, como o Android e a 1.2, o cursor continua desenhado na imagem.
- **Quem se destaca:** o cursor do outro aparelho nunca fica menor que um cursor comum. O daqui vira um ponto quando só se olha e some quando se controla. Durante o movimento, o de lá acompanha a mão sem esperar a rede.

## Copiar e colar, teclado e som (1.4)

- **Área de transferência:** só com permissão de mouse e teclado, e só com a tela aberta. O que se copia aqui vai antes do primeiro clique ou tecla; o que se copia lá vem na hora. O que já estava copiado lá antes de abrir não vem.
- **Senhas:** o que um gerenciador marca como segredo só sai quando a pessoa manda colar, e chega marcado.
- **Arquivos copiados:** vão de quem vê para quem é visto, pelo envio comum, quando a pessoa manda colar. A tecla é segurada até eles chegarem. Se a pessoa mexer em outra coisa nesse tempo, nada é colado sozinho.
- **Limites:** 32 MB direto e 4 MB pela internet. Registros próprios (tipos 14 e 15), que as versões antigas ignoram.
- **Teclado inteiro no Windows:** um gancho de teclado em linha própria, que só existe enquanto a imagem tem o foco. Todas as teclas passam por ele, porque as que seguiam pela fila da janela chegavam depois das outras: Win+D virava Win e depois D. Ficam no PC F11, volume e Num Lock.
- **Teclado inteiro no Mac:** um event tap, com a permissão de Acessibilidade, também só enquanto a imagem tem o foco.
- **Som no Windows:** WASAPI em loopback. **No Mac:** ScreenCaptureKit, com a mesma permissão da tela e sem o que o próprio app toca. O microfone não é usado.
- **Formato:** PCM de 48 kHz em estéreo na rede local; pela internet, ADPCM de 24 kHz em um canal, cerca de 12 KB por segundo. Silêncio não é enviado.
- **Espera:** curta, e o que atrasa é jogado fora, para o som não ficar atrás da imagem.

## O app para Mac

Pacote `app.alvis.home`, em Avalonia, com o mesmo núcleo em C# e as mesmas telas do Windows.

- **Lista de aparelhos:** o Mac usa a linha do Windows com `|mac` no fim. As versões 1.0 o veem como um PC e funcionam com ele sem atualizar.
- **Conta:** a mesma pasta do Alvis para Mac (`~/.config/coding-opus/opus-account`), com a mesma trava. Lá os arquivos não são cifrados; só a própria pessoa pode abri-los. Os do Home ficam ao lado, em `home`.
- **Tela:** ScreenCaptureKit. Em telas Retina a imagem é lida no máximo em 2560 × 1600.
- **Mouse e teclado:** o Ctrl de quem controla vira Command. Os códigos de tecla vão pela posição; as letras prontas não dependem do teclado do Mac.
- **Quem usa o Mac para ver outro aparelho:** letras e números vão como teclas, e o resto vai pronto. Option só vai como Alt junto de uma tecla que não escreve, porque no Mac ela serve para escrever ç e outros sinais.
- **Permissões:** Gravação de Tela e Acessibilidade são pedidas só quando fazem falta. Sem a primeira, quem tenta ver recebe o motivo e o Mac mostra como liberar.
- **Bloqueio:** o macOS não avisa; o app confere uma vez por segundo.
- **Assinatura:** só a de integridade. Uma conta de desenvolvedor da Apple evitaria o aviso na primeira abertura e a perda das permissões a cada atualização.
