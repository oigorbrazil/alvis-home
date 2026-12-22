# Alvis Home: plano

**Goal:** um app Windows para ver as telas e enviar arquivos entre os aparelhos da conta Alvis.

**Architecture:** `core` (sem interface) concentra conta, sinais, conexões, tela e arquivos em um `HomeNode`. `app` (WPF) só mostra o estado do nó e chama os métodos dele. `tests` sobe dois nós contra um serviço falso local.

**Tech Stack:** C#, .NET 10, WPF, GDI para captura. Sem pacotes externos.

**Spec:** [design.md](design.md)

**Execução:** nativa, nesta sessão, sem subagentes.

## Global Constraints

- `apps/alvis` não muda.
- Nenhum código do RustDesk (AGPL-3.0) entra no projeto.
- Interface em português, com os tokens do Alvis.
- Os testes usam conta falsa, `127.0.0.1` e uma tela sintética. Não usam a conta real.

## Review Focus

- Nome de arquivo hostil (`..\x`, `CON`, `a:b`): recusado antes de gravar.
- Queda no meio de um envio: não sobra arquivo com o nome final.
- Permissão retirada durante a sessão: a transmissão para na hora.
- Aparelho da conta com outra chave: não herda a permissão antiga.
- Mensagem inicial repetida: ignorada.

## Tarefas

### 1. Cofre e conta — `core/Vault.cs`, `core/Account.cs`

- `Vault(string folder)`: `Read(name)`, `Save(name, JsonObject)`, `Remove(name)`, `Turn()`.
- `Account(Vault, Service)`: `Session`, `Current(stale)`, `Mine(path, body, method, prefer)`, `SignIn(kind, email)`, `Code(value)`, `Leave()`.
- Testes: ida e volta no cofre, renovação única com dois processos concorrentes, código por e-mail, login no navegador com PKCE.

### 2. Criptografia e sinais — `core/Crypto.cs`, `core/Realtime.cs`, `core/Signals.cs`

- `Identity`: chave P-256, ponto comprimido em 44 caracteres. `Sealer`: AES-GCM com contador.
- `Realtime`: um WebSocket, vários tópicos, reconexão.
- `Signals.Send(device, JsonObject)`, evento `Received(device, JsonObject)`.
- Testes: ponto comprimido, compatibilidade com o canal Python do Android, repetição e horário vencido recusados.

### 3. Conexões — `core/Links.cs`

- `ILink`: `Send(kind, body)`, `Receive()`, `Direct`.
- `Links.Meet(...)`: tenta direto e passa para a internet.
- Testes: direto em `127.0.0.1`, reserva quando nenhum lado aceita, prova errada recusada, registro adulterado encerra.

### 4. Permissões, tela e arquivos — `core/Grants.cs`, `core/Screen.cs`, `core/Input.cs`, `core/Files.cs`, `core/Phones.cs`, `core/HomeNode.cs`

- Testes: pergunta uma vez e lembra, recusa, retirada durante a sessão, quadro inteiro e região, arquivos e pastas, nome hostil, cancelamento, quadro do Android.

### 5. Interface — `app/`

- Janela, painel, sessão de tela, barra de aviso, login, folhas, transferências, histórico e configurações.
- Teste: cada tela desenhada em claro, escuro, janela estreita e texto a 150%.

### 6. Programa — `build.ps1`

- `dist/AlvisHome.exe` único, com licenças. Teste: abrir o programa pronto contra o serviço falso.
