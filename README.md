# Meu Cooler

Controle de ventoinhas, temperaturas e modo turbo para o notebook **Acer Predator Helios 300 (PH315-52)** no Windows, para quem ficou sem o PredatorSense.

![Telas do app](docs/telas.png)

*Imagem gerada pelo próprio app com valores de exemplo.*

## O que faz

- Temperatura de CPU e GPU e rotação das ventoinhas, com gráfico do último par de minutos.
- Ventoinhas em **Auto**, **Máximo** ou **Manual** (30% a 100%, CPU e GPU separadas).
- **Turbo**: ventoinhas no máximo mais o overclock do próprio firmware.
- Ícone perto do relógio, atalho por tecla à sua escolha e opção de abrir junto com o Windows.

Um único arquivo C#, sem instalador de terceiros, sem driver, sem internet.

## Onde foi testado

Apenas um notebook: **PH315-52, BIOS 1.12, Windows 11**, i7-9750H e GTX 1660 Ti, com o *PredatorSense Service* antigo da Acer ainda instalado.

| Item | Situação |
|---|---|
| Leitura de temperatura e RPM | Funciona |
| Máximo, Turbo e volta para Auto | Funciona (cerca de 4000 a 6150 RPM) |
| Manual | Funciona em valores altos. Com 40% a rotação ficou igual à do Auto (~4000 RPM) |
| Overclock da GPU no turbo | O firmware recusa esse ajuste neste modelo |
| Tecla dedicada como atalho para abrir o app | Funciona (configurada em "Tecla de atalho") |
| Evento de firmware de botão turbo separado | No código, **não testado** (o notebook usado só tem a tecla dedicada) |
| Abrir no boot | Implementado, **ainda não testado** |

**CoolBoost:** é ligado pelo *Acer Quick Access*, não por este app. No notebook testado, o Máximo deu a mesma rotação com ele ligado ou desligado. Ligar o CoolBoost pode tirar as ventoinhas do modo escolhido; o app mostra o modo que ficou valendo.

Em **Auto**, o firmware não informa a porcentagem, então o valor com `≈` é estimado pela rotação.

Outros modelos Predator/Nitro podem usar a mesma interface com valores diferentes. **Não presuma que funciona.**

## Instalar

Precisa do Windows 10 ou 11 com .NET Framework 4 (já vem no sistema). Abra o PowerShell **como administrador** na pasta do projeto:

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

Para remover:

```powershell
powershell -ExecutionPolicy Bypass -File .\uninstall.ps1
```

Só compilar, sem instalar: `.\build.ps1` (gera `bin\MeuCooler.exe`).

## Segurança

- O app pede **administrador**, exigência do Windows para falar com o firmware.
- Mexer em ventoinhas e overclock é **por sua conta e risco**.
- No Manual, se CPU ou GPU chegarem a 90 °C, as ventoinhas vão para o máximo.
- Ao escolher **Sair** no ícone, o controle volta para o automático. Se o processo for encerrado à força, o último modo pode continuar até você reiniciar.
- Há um gancho de teclado só para o atalho: a tecla pressionada é comparada com a escolhida e nada mais é guardado.
- Os eventos do firmware (botão turbo) vão para `%LOCALAPPDATA%\MeuCooler.log`.

## Como funciona

A Acer expõe a classe WMI `root\wmi:AcerGamingFunction`. O app usa:

| Método | Uso |
|---|---|
| `GetGamingSysInfo` | entrada `1 \| (sensor << 8)`; sensores 1 temp. CPU, 2 RPM CPU, 6 RPM GPU, 10 temp. GPU |
| `SetGamingFanBehavior` | `9 \| (modo << 16) \| (modo << 22)`; modos 1 auto, 2 máximo, 3 manual |
| `SetGamingFanSpeed` | `ventoinha \| (porcentagem << 8)`; ventoinhas 1 CPU, 4 GPU |
| `SetGamingMiscSetting` | índices 5 e 7, valor 2 liga o overclock, 0 desliga |
| `SetGamingLED` | `0x10001` acende a luz do turbo, `0x1` apaga |

O botão turbo chega pelo evento `APGeEvent` (função 7, tecla 4).

Para testar os modos num notebook (leva uns 30 s e grava um relatório), em um PowerShell como administrador:

```powershell
Start-Process .\bin\MeuCooler.exe -ArgumentList '--selftest', "$PWD\selftest.txt" -Wait
```

## Créditos

O formato dos comandos veio do estudo do driver `acer-wmi` do Linux, em especial da versão para o PH315-52 de [rakhenmanoa](https://github.com/rakhenmanoa/acer-ph315-52-fan-control-linux-wmi).

## Licença

[MIT](LICENSE). Projeto independente, sem vínculo com a Acer. *Acer*, *Predator* e *PredatorSense* são marcas dos respectivos donos.
