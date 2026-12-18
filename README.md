<div align="center">

<img src="docs/logo.png" width="112" alt="Lugom Dualsense Systray">

# Lugom Dualsense Systray

**Veja a bateria do seu controle de PS5 direto na bandeja do Windows — e receba um aviso quando ele carregar ou estiver acabando.**

[![Release](https://img.shields.io/github/v/release/Shadowtampa/lugom-dualsense-systray?label=download)](https://github.com/Shadowtampa/lugom-dualsense-systray/releases/latest)
![Windows 10/11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?logo=windows&logoColor=white)
![Tamanho](https://img.shields.io/badge/tamanho-~35%20KB-brightgreen)
[![Licença MIT](https://img.shields.io/badge/licen%C3%A7a-MIT-blue)](LICENSE)

<br>

<img src="docs/icons.png" alt="Ícones da bandeja em cada estado" width="760">

</div>

---

O Windows não mostra em lugar nenhum quanto de bateria o DualSense tem. Você só descobre quando a luz começa a piscar no meio da partida. O **Lugom Dualsense Systray** resolve isso com um ícone pequeno ao lado do relógio, que mostra a carga em tempo real e te avisa nos momentos que importam.

## ✨ Recursos

- 🔋 **Bateria sempre à vista**: um anel em volta do controle mostra o nível e muda de cor (verde, amarelo, vermelho e azul carregando). Se preferir, o anel mostra a porcentagem no lugar do controle
- 🔔 **Alertas configuráveis**
  - ao carregar até **50, 60, 70, 80, 90 ou 100%**
  - quando cair para **50, 40, 30, 20 ou 10%**
- 🎮 **USB e Bluetooth**: e se estiver nos dois ao mesmo tempo, aparece uma vez só
- 🕹️ **DualSense e DualSense Edge**, inclusive vários controles ao mesmo tempo
- 🚀 **Inicia com o Windows** com um clique
- 🪶 **Levíssimo**: um único `.exe` de ~35 KB, sem instalador, sem dependências e sem nada rodando além dele
- 🔒 **Sem internet e sem telemetria**: o app só conversa com o controle

## 📥 Instalação

1. Baixe o **`DualSenseBattery.exe`** na [página de releases](https://github.com/Shadowtampa/lugom-dualsense-systray/releases/latest).
2. Coloque o arquivo numa pasta definitiva, por exemplo:
   ```
   %LOCALAPPDATA%\Programs\DualSenseBattery\
   ```
3. Dê dois cliques nele. O ícone aparece na bandeja (se não aparecer, procure na setinha `^`).
4. Clique com o botão direito no ícone → **Iniciar com o Windows**.

> [!NOTE]
> Como o executável não é assinado digitalmente, o Windows SmartScreen pode mostrar um aviso na primeira vez. Clique em **Mais informações → Executar assim mesmo**. Se preferir, compile você mesmo a partir do código-fonte (veja [Compilando](#compilando)): leva dois segundos.

## 🖱️ Como usar

| Ação | O que acontece |
| --- | --- |
| Passar o mouse no ícone | Mostra o nível e o status de cada controle |
| Clique esquerdo | Mostra uma notificação com o status atual |
| Clique direito | Abre o menu de configurações |

**Menu:**

```
DualSense: 70% (Bluetooth)
──────────────────────────────
Avisar ao carregar até       ▸   50% · 60% · 70% · 80% · 90% · 100% (carga completa)
Avisar quando cair para      ▸   50% · 40% · 30% · 20% · 10%
Verificar a cada             ▸   15 s · 30 s · 1 min · 2 min · 5 min
Mostrar número no ícone
Iniciar com o Windows
──────────────────────────────
Atualizar agora
Testar notificação
Sair
```

Por padrão vêm ligados os alertas de **100% (carga completa)** e de **20%**.

Cada alerta toca **uma vez** quando o nível passa do limite e só volta a valer depois que o nível volta para o outro lado. Ao conectar o controle, os limites que ele já passou não disparam, para não chover notificações.

As configurações ficam salvas em `%APPDATA%\DualSenseBattery\settings.ini`.

> [!TIP]
> Se os alertas não aparecerem, use **Testar notificação**. Se nem o teste aparecer, confira se o *Não Perturbe* está desligado e se as notificações estão permitidas em **Configurações → Sistema → Notificações**.

## ⚙️ Como funciona

O app lê os relatórios HID que o próprio controle envia, usando só APIs nativas do Windows (`hid.dll` e `setupapi.dll`):

| Conexão | Relatório | Byte de status |
| --- | --- | --- |
| USB | `0x01` (64 bytes) | 53 |
| Bluetooth | `0x31` (78 bytes) | 54 |

No byte de status, os **4 bits baixos** trazem o nível (0 a 10, ou seja, passos de 10%) e os **4 bits altos** trazem o estado de carga (`0` descarregando, `1` carregando, `2` completo).

No Bluetooth, o controle começa mandando um relatório simplificado, sem bateria. Ler o *feature report* `0x05` faz ele passar para o relatório completo `0x31`, o mesmo que o Steam faz. O MAC do controle, lido no *feature report* `0x09`, identifica o mesmo controle no USB e no Bluetooth.

O protocolo é documentado publicamente, por exemplo no driver [`hid-playstation`](https://github.com/torvalds/linux/blob/master/drivers/hid/hid-playstation.c) do Linux.

<a id="compilando"></a>
## 🛠️ Compilando

Não precisa instalar nada: o compilador C# do .NET Framework 4 já vem em todo Windows 10 e 11.

```bat
git clone https://github.com/Shadowtampa/lugom-dualsense-systray.git
cd lugom-dualsense-systray
build.cmd
```

O executável sai em `bin\DualSenseBattery.exe`.

Para conferir a leitura sem abrir a bandeja, compile como app de console e rode com `--print`:

```bat
%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /out:bin\dsprint.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll src\DualSenseBattery.cs
bin\dsprint.exe --print
```
```
DualSense AA:BB:CC:DD:EE:FF [USB]: 30% Charging
```

As imagens de `docs/` são geradas a partir do próprio código de desenho do app por [`scripts/render-docs.ps1`](scripts/render-docs.ps1).

## ❓ Perguntas frequentes

<details>
<summary><b>Por que a porcentagem só anda de 10 em 10?</b></summary>

O controle informa a bateria em 11 níveis (0 a 10). Não existe uma leitura mais fina que essa.
</details>

<details>
<summary><b>O ícone diz "não conectado", mas o controle está ligado.</b></summary>

Ferramentas como **DS4Windows** com **HidHide** escondem o controle original do resto do sistema, e o app deixa de enxergá-lo. Libere o `DualSenseBattery.exe` na lista de aplicativos permitidos do HidHide.
</details>

<details>
<summary><b>Atrapalha os jogos ou o Steam?</b></summary>

Não. O app abre o controle em modo compartilhado, só lê, e faz isso uma vez a cada intervalo configurado (30 s por padrão).
</details>

<details>
<summary><b>Como desinstalar?</b></summary>

Desmarque **Iniciar com o Windows**, clique em **Sair** e apague o `.exe` e a pasta `%APPDATA%\DualSenseBattery`.
</details>

## 📄 Licença

[MIT](LICENSE) © Luis Gomes

<sub>DualSense e PlayStation são marcas registradas da Sony Interactive Entertainment. Este é um projeto independente, sem qualquer vínculo com a Sony.</sub>
