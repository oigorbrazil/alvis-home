# Alvis Home

Os aparelhos da sua conta Alvis em um painel só: veja a tela de cada um e envie arquivos entre eles.

## Baixar

Na página de [versões](https://github.com/oigorbrazil/alvis-home/releases/latest):

- **Android 8 ou mais novo:** `AlvisHome.apk`. O Android pede para permitir a instalação de apps pelo navegador.
- **Windows 10 ou 11 (64 bits):** `AlvisHome.exe`. O programa não tem assinatura digital, então o Windows pode mostrar um aviso na primeira vez.

![Painel do Alvis Home](docs/telas/painel.png)

## Usar

1. Abra `AlvisHome.exe`. Não há instalação. Se o Alvis já está conectado neste PC, o Home usa a mesma conta.
2. Copie o mesmo arquivo para o outro PC (o botão **+** salva uma cópia) e entre com a mesma conta.
3. Clique no cartão do outro PC. Na primeira vez, confirme lá o que este aparelho pode fazer: ver a tela, enviar arquivos, usar mouse e teclado.

Para enviar arquivos, solte-os no cartão. Eles chegam em `Downloads\Alvis Home`, ou na pasta escolhida em Configurações.

### No celular Android

Instale `AlvisHome.apk` e entre com a mesma conta. No celular você vê o painel, abre a tela dos PCs, usa mouse e teclado se o PC liberar e envia arquivos, também pelo **Compartilhar** de outros apps.

- Toque clica, segurar é o botão direito, arrastar arrasta. Dois dedos rolam ou aproximam.
- Os PCs precisam da versão atual do `AlvisHome.exe`. Uma cópia antiga não reconhece o celular.
- O caminho contrário, ver a tela do celular no PC, usa o app Alvis: abra o cartão do celular no PC e, no menu do app Alvis, entre em **Sessões** e toque em **Mostrar minha tela em NOME · Home**.

O Windows pode perguntar se o Alvis Home aceita conexões na rede. Com **Permitir**, a tela e os arquivos vão direto pela rede local. Sem isso, tudo funciona pela internet, mais devagar.

## Segurança

- Entrar na conta não libera nenhuma tela. Cada PC guarda quem pode acessá-lo, ligado à chave daquele aparelho.
- Enquanto alguém vê o PC, um aviso com **Parar** fica sobre as outras janelas. Nenhuma imagem é lida antes de ele aparecer.
- Tela, arquivos e comandos são cifrados de ponta a ponta (ECDH P-256, HKDF, AES-256-GCM), também quando passam pela internet.
- Com o Windows bloqueado, a tela não abre.

## Limites

- Ver a tela funciona para PCs Windows e para o Android. Mac não está incluído.
- O Alvis Home do celular não mostra a tela do próprio celular nem recebe arquivos.
- Ao sair do app, a tela do PC fecha depois de 30 segundos. Um envio em andamento continua.
- A tela de permissão do Windows (UAC) não aparece nem pode ser controlada.
- Pela internet, a velocidade é limitada pelo plano gratuito do serviço da conta.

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

Os testes `Android.` rodam o núcleo do celular no Java deste PC (defina `JAVA_HOME`). Para conferir o app em um emulador, gere o APK de conferência com `py android\build.py --teste <pasta>`, inicie `AlvisHome.Tests.exe --android <pasta das fotos>` e só então instale e abra esse APK. No fim ele apaga os próprios dados; instale o APK normal por cima.

`android/core` tem o mesmo protocolo em Java e `android/app` a interface do celular. `core/` tem conta, aparelhos, conexão, tela e arquivos. `app/` tem a interface. `tests/` usa um serviço falso neste PC e uma tela desenhada: a conta e a tela reais não são usadas, exceto uma captura que é descartada na hora.

O desenho está em `docs/design.md`. RustDesk e LocalSend serviram de referência de funcionamento; nenhum código deles foi usado.

## Licença

[MIT](LICENSE). A fonte Inter segue a [SIL Open Font License 1.1](app/Fonts/Inter-OFL.txt) e o nv-websocket-client, incluído no APK, a [Apache License 2.0](android/Apache-2.0.txt).
