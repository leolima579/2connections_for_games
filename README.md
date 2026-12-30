# 2Connections For Games

**Play on your phone's mobile data while the rest of your PC stays on Wi-Fi.**

Unstable Wi-Fi ruins online games: lag spikes, disconnects, getting kicked mid-fight. 2Connections For Games lets you plug your phone into the PC over USB and send **only the games you choose** through the phone's connection. Downloads, browser, Discord and everything else keep using Wi-Fi.

It is a single small Windows app with a dark interface, available in **English, Español, Português and Polski**. Free and open source (MIT).

![2Connections For Games: Programs tab, with Medivia checked to use the phone connection](docs/screenshot.png)

## Download

**[⬇ Download the latest version](https://github.com/leolima579/2connections_for_games/releases/latest)**: get `2ConnectionsForGames.exe` from the *Assets* list. There's nothing to install; just run it.

> Windows may show a blue *"Windows protected your PC"* (SmartScreen) screen, because the program is new and not code-signed. Click **More info › Run anyway**. You can also [build it yourself](#building-from-source) from this source code.

> 🛡️ **Scan it first.** Before running this, or *any* file you download from the internet, upload it to **[VirusTotal](https://www.virustotal.com)**. It checks the file with dozens of antivirus engines for free. Make it a habit for every download, not just this one.

---

## Features

- **Per-game routing.** Pick the programs that should use the phone. Everything else stays on Wi-Fi.
- **Two modes:**
  - 🛡️ **Shield Mode:** the selected games *always* use the phone's internet, so Wi-Fi fluctuations never reach them.
  - 🪂 **Parachute Mode:** the phone stays on standby and uses no data. The app checks the Wi-Fi internet every second. If it drops, the selected games switch to the phone right away and switch back once the Wi-Fi is stable again. A notification appears next to the clock when this happens.
- **Automatic phone detection.** Plug in the phone, turn on USB tethering, and the app finds it.
- **Suggested games.** Programs whose name or window title matches your suggestion list (by default *Medivia*, *Tibia* and *PokeXGames*) show up first and can be checked automatically. You can edit the list.
- **Data usage monitor.** See how much mobile data each game client uses: now, last minute, last hour, average per hour and total. The app also shows the real total that went through the phone today and this month.
- **Runs in the background.** Minimize it to the tray. It can start the separation by itself as soon as the phone is connected.
- **Four languages.** Click a flag to switch between EN, ES, PT and PL. Your choice is remembered.

## Requirements

- Windows 10 or 11.
- .NET Framework 4.x (already part of Windows).
- An Android phone with **USB tethering** or an iPhone with **Personal Hotspot** over USB. iPhones need the Apple Devices app or iTunes installed.
- Administrator rights: the app creates network routes, and Windows only allows that to administrators.

## How to use

1. Run **`2Connections For Games.exe`** and accept the administrator prompt.
2. Connect your phone with a USB cable and turn on tethering:
   - **Android:** Settings › Connections › Mobile Hotspot and Tethering › USB tethering
   - **iPhone:** Settings › Personal Hotspot › Allow Others to Join
3. In the **Programs** tab, check the games that should use the phone.
4. In the **Mode** tab, choose **Shield** or **Parachute**.
5. Click the green **Start** button at the top.

> **First time with a game that is already open:** its current connection started on Wi-Fi. Log out and back in once, and it will go through the phone. The *Connections* tab shows where each connection is going.

Minimizing sends the app to the tray, and it keeps working. Closing it puts everything back to normal.

## How it works

- When the phone is detected, its network adapter gets a **low priority** (interface metric 500). Windows keeps using Wi-Fi as the default connection.
- The app watches the TCP connections of the checked programs and learns the IP addresses of their game servers.
- For each of those servers it adds a **temporary host route** (`netsh … store=active`) through the phone's gateway. Only traffic to those servers uses the phone.
- **Parachute Mode** checks the internet *through the Wi-Fi adapter specifically*: an ICMP ping to 1.1.1.1 / 8.8.8.8 sent from the Wi-Fi IP, with a TCP fallback for networks that block ping. The routes are only added while the Wi-Fi is down.
- Data usage per client is read from the Windows per-connection TCP statistics. The phone total comes from the adapter's byte counters.
- Every route is removed when you stop or close the app. Routes never survive a reboot.

## Limitations

- Routing is **per server IP address**. Another program that talks to the same server IP also goes through the phone. This is rare with game servers.
- IPv4 only.
- It **separates** the connections; it does not combine their speed.
- When the Parachute opens, the game may disconnect once, because its old connection was on the Wi-Fi that dropped. Log in again and it connects through the phone. Switching back to Wi-Fi does not drop the game: it stays on the phone until you log in again.
- If the Wi-Fi loses signal completely (the adapter disconnects), Windows itself sends the whole PC through the phone.

## Privacy

- The app does not collect or send any data.
- The only network traffic it creates itself is the Wi-Fi health check (ping / TCP connect to 1.1.1.1 and 8.8.8.8) in Parachute Mode.
- Settings, the log and data-usage totals stay on your PC in `%APPDATA%\2ConnectionsForGames`.

## Building from source

No Visual Studio needed: the C# compiler that ships with Windows is enough.

```bat
build.bat
```

This produces `2Connections For Games.exe` in the project folder.

| File | Purpose |
|---|---|
| `src/TwoConnectionsForGames.cs` | The app: networking, routing, data usage, Parachute monitor and the UI |
| `src/Translations.cs` | Spanish (Venezuela) and Polish texts |
| `src/app.manifest` | Asks for administrator rights; DPI awareness |
| `build.bat` | Builds the executable |

The code is kept compatible with C# 5 so it builds with the built-in .NET Framework compiler (`csc.exe`).

## Contributing

Issues and pull requests are welcome: bug reports, new translations, more suggested games, ideas.

## License

[MIT](LICENSE): free to use, modify and share, including commercially, as long as the copyright notice is kept.

---

### Português (resumo)

Jogue pela internet do celular (ancoragem USB) enquanto o resto do PC continua no Wi-Fi.

- **Modo Escudo:** os jogos marcados usam sempre o celular.
- **Modo Paraquedas:** o celular fica de reserva e só entra se a internet do Wi-Fi cair.

Também mostra o consumo de dados por cliente e funciona em inglês, espanhol, português e polonês.

**[Baixe o .exe aqui](https://github.com/leolima579/2connections_for_games/releases/latest)**: não precisa instalar nem compilar. Se o Windows mostrar a tela azul do SmartScreen, clique em *Mais informações › Executar assim mesmo*. Código aberto, licença MIT.

> 🛡️ **Verifique antes de abrir.** Antes de executar este, ou *qualquer* arquivo baixado da internet, envie-o ao **[VirusTotal](https://www.virustotal.com)**. Ele analisa o arquivo com dezenas de antivírus, de graça. Faça disso um hábito em todo download, não só neste.
