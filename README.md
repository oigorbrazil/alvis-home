<img src="app/Boneco.png" width="140" alt="O boneco do Alvis segurando uma casinha">

# Alvis Home

Os aparelhos da sua conta Alvis em um painel só: veja a tela de cada um e envie arquivos entre eles.

## Baixar

Na página de [versões](https://github.com/oigorbrazil/alvis-home/releases/latest):

- **Android 8 ou mais novo:** `AlvisHome.apk`. O Android pede para permitir a instalação de apps pelo navegador.
- **Windows 10 ou 11 (64 bits):** `AlvisHome.exe`. O programa não tem assinatura digital, então o Windows pode mostrar um aviso na primeira vez.
- **Mac com macOS 14 ou mais novo:** `AlvisHome-Mac-AppleSilicon.zip` para chips M1, M2 e seguintes, ou `AlvisHome-Mac-Intel.zip`. No menu da maçã, **Sobre Este Mac** mostra o chip.

![Painel do Alvis Home](docs/telas/painel.png)

## Usar

1. Abra `AlvisHome.exe`. Não há instalação. Se o Alvis já está conectado neste PC, o Home usa a mesma conta.
2. Instale também no outro aparelho e entre com a mesma conta. Para outro PC, o botão **+** salva uma cópia.
3. Clique no cartão do outro aparelho. Na primeira vez, confirme lá o que este aparelho pode fazer: ver a tela, enviar arquivos, usar mouse e teclado.

Ao abrir a tela, o mouse e o teclado já funcionam lá, se o outro aparelho liberou. Clique na imagem e tudo o que você digitar vai para ele, inclusive Alt+Tab, a tecla Windows e Esc. Clicar fora da imagem devolve o teclado. Neste PC ficam só Ctrl+Alt+Del, Windows+L, as teclas de volume, Num Lock e F11, que é a tela cheia.

**Copiar e colar** funciona entre os dois enquanto a tela está aberta, com texto e imagens, nos dois sentidos. Arquivos copiados aqui são enviados e colados lá quando você manda colar. Sem abrir a tela, use **Enviar o que copiei** no menu **⋯** do cartão. Depois é só colar no outro aparelho.

**O som** do outro aparelho toca aqui. O botão do alto-falante, na barra da tela, desliga. O microfone nunca é usado.

Copiar, colar e o som pedem a versão 1.4 ou mais nova nos dois lados.

Para enviar arquivos, solte-os no cartão. Eles chegam em `Downloads\Alvis Home`, ou na pasta escolhida em Configurações.

Na janela da tela, ao lado da qualidade, escolha os quadros por segundo: automático, 15, 30, 60 ou 120. Na rede local, o automático vai até 60. O cursor do outro aparelho aparece por cima da imagem, em tamanho fácil de ver, e o deste vira um ponto discreto. Quando você usa o mouse de lá, só o cursor de lá aparece. Para tudo isso, os dois lados precisam da versão 1.3 ou mais nova.

O Windows e o Mac podem perguntar se o Alvis Home usa a rede local. Com **Permitir**, a tela e os arquivos vão direto pela rede local. Sem isso, tudo funciona pela internet, mais devagar.

### No celular Android

Instale `AlvisHome.apk` e entre com a mesma conta. No celular você vê o painel, abre a tela dos PCs com som, usa mouse e teclado se o PC liberar e envia arquivos, também pelo **Compartilhar** de outros apps.

- O menu **⋮** da tela tem a qualidade, os quadros por segundo e o som. O botão do mouse alterna entre controlar o PC e só mover a imagem.
- Copiar e colar entre o celular e os outros aparelhos ainda não existe.
- Toque clica, segurar é o botão direito, arrastar arrasta. Dois dedos rolam ou aproximam.
- Os PCs precisam da versão atual do `AlvisHome.exe`. Uma cópia antiga não reconhece o celular.
- O caminho contrário, ver a tela do celular no PC, usa o app Alvis: abra o cartão do celular no PC e, no menu do app Alvis, entre em **Sessões** e toque em **Mostrar minha tela em NOME · Home**.

### No Mac

O jeito mais curto é colar esta linha no **Terminal**. Ela baixa a versão certa para o seu Mac, instala em Aplicativos e abre:

```bash
curl -fL "https://github.com/oigorbrazil/alvis-home/releases/latest/download/AlvisHome-Mac-$([ "$(uname -m)" = arm64 ] && echo AppleSilicon || echo Intel).zip" -o /tmp/alvis-home.zip && ditto -x -k /tmp/alvis-home.zip /Applications && open "/Applications/Alvis Home.app"
```

Sem o Terminal:

1. Abra o ZIP e arraste **Alvis Home** para a pasta **Aplicativos**.
2. Abra o app. Ele não tem a assinatura paga da Apple, então o macOS o bloqueia na primeira vez: vá em **Ajustes do Sistema → Privacidade e Segurança**, desça até o aviso sobre o Alvis Home e clique em **Abrir Mesmo Assim**.

Depois de instalar, entre com a mesma conta. Já dá para ver os outros aparelhos e trocar arquivos. Para os outros verem a tela do Mac, libere **Gravação de Tela**. Para usarem o mouse e o teclado dele, libere **Acessibilidade**. O app leva você ao ajuste certo, em **Configurações → Permissões do macOS**.

- Depois de atualizar o app, o macOS pode exigir essas duas permissões de novo. Remova o Alvis Home da lista com o botão **−** e libere outra vez.
- Ao controlar um PC pelo Mac, **Command** faz o papel do Ctrl, e **Control**, o do Ctrl da direita. Ao controlar o Mac, o Ctrl e a tecla Windows do PC viram Command: **Windows+Tab** troca de app. **⌘Tab** vira Alt+Tab e **⌘Espaço** abre o Iniciar do PC; para isso, este Mac também precisa da permissão de **Acessibilidade**. A tela cheia é **⌃⌘F**.
- Versões novas do macOS podem perguntar se o Alvis Home pode colar de outros apps. Sem essa permissão, copiar e colar não funciona.
- Ao fechar a janela, o app continua na barra de menus. Para sair de vez, use ⌘Q.

## Segurança

- Entrar na conta não libera nenhuma tela. Cada PC guarda quem pode acessá-lo, ligado à chave daquele aparelho.
- Enquanto alguém vê o PC, um aviso com **Parar** fica sobre as outras janelas. Nenhuma imagem é lida antes de ele aparecer.
- Tela, arquivos e comandos são cifrados de ponta a ponta (ECDH P-256, HKDF, AES-256-GCM), também quando passam pela internet.
- Com o Windows ou o Mac bloqueado, a tela não abre.

## Limites

- Ver a tela funciona para PCs Windows, Macs e Android.
- Copiar em um aparelho e colar em outro ainda não funciona: use o envio de arquivos.
- O Alvis comum mostra o Mac com o nome “Windows Home” na lista de aparelhos dele.
- O Alvis Home do celular não mostra a tela do próprio celular nem recebe arquivos.
- Ao sair do app, a tela do PC fecha depois de 30 segundos. Um envio em andamento continua.
- A tela de permissão do Windows (UAC) não aparece nem pode ser controlada.
- Pela internet, a velocidade é limitada pelo plano gratuito do serviço da conta: no máximo 15 quadros por segundo.
- A leitura pela placa de vídeo, a mais rápida, depende do Windows 11 ou de uma placa que a aceite. Sem ela, o PC mostrado não passa de uns 25 quadros por segundo.

## Desenvolver

Windows: .NET 10, WPF, nenhum pacote externo. Android: Java, JDK 21 e SDK 35, sem Gradle; só o nv-websocket-client.

Os programas prontos saem em `dist/`, que fica fora do repositório. O APK precisa de `~/.opus-android-signing` com `nv-2.14.jar` (o nv-websocket-client do Maven Central), a chave `local.p12` e o arquivo `password` com a senha dela. A chave nunca entra no repositório.

```powershell
dotnet run --project app
dotnet build tests; .\tests\bin\Debug\net10.0-windows\AlvisHome.Tests.exe
.\tests\bin\Debug\net10.0-windows\AlvisHome.Tests.exe --telas telas
powershell -ExecutionPolicy Bypass -File build.ps1
.\tests\bin\Debug\net10.0-windows\AlvisHome.Tests.exe --programa (Resolve-Path dist\AlvisHome.exe)
py android\build.py
```

No Mac, `mac/build.sh` monta o app e o ZIP em `mac/dist`. A interface é em Avalonia, e os testes do núcleo são os mesmos do Windows:

```bash
mac/build.sh
dotnet run --project mac/tests
dotnet run --project mac/tests -- --telas telas
```

O fluxo `.github/workflows/mac.yml` monta e testa em Macs do GitHub, com Apple Silicon e Intel: lê a tela, move o mouse, digita e abre o app pelo ZIP.

Os testes `Android.` rodam o núcleo do celular no Java deste PC (defina `JAVA_HOME`). Para conferir o app em um emulador, gere o APK de conferência com `py android\build.py --teste <pasta>`, inicie `AlvisHome.Tests.exe --android <pasta das fotos>` e só então instale e abra esse APK. No fim ele apaga os próprios dados; instale o APK normal por cima.

`android/core` tem o mesmo protocolo em Java e `android/app` a interface do celular. `core/` tem conta, aparelhos, conexão, tela e arquivos. O que depende do sistema fica em `core/Windows` e `core/Mac`. `app/` tem a interface do Windows e `mac/`, a do Mac. `tests/` usa um serviço falso neste PC e uma tela desenhada: a conta e a tela reais não são usadas, exceto uma captura que é descartada na hora. Os testes do Mac que fotografam a tela rodam no GitHub.

O logo é o boneco do Alvis com uma casinha. `art/logo.py` monta a cena no Blender a partir do arquivo original do boneco, que não está aqui, e `dotnet run art/icones.cs` corta `art/boneco.png` para cada app.

O desenho está em `docs/design.md`. RustDesk e LocalSend serviram de referência de funcionamento; nenhum código deles foi usado.

## Licença

[MIT](LICENSE). A fonte Inter segue a [SIL Open Font License 1.1](app/Fonts/Inter-OFL.txt) e o nv-websocket-client, incluído no APK, a [Apache License 2.0](android/Apache-2.0.txt). O app do Mac traz as licenças do que inclui em **Configurações → Licenças**.
