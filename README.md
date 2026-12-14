# ZSWatchDog

Ľahká Windows aplikácia (.NET 8, Windows Forms) bez hlavného okna, ktorá beží v System Tray a semaforovou ikonkou ukazuje stav Zscaleru:

| Ikona | Stav | Význam |
|---|---|---|
| 🟢 | Zelená | Zscaler nebeží, nie je aktívny jeho adaptér ani proxy. |
| 🟡 | Žltá | Tunel nebeží, ale beží `ZSATray` / `ZSAService` / `ZSAUpdater`, alebo je zapnuté `ProxyEnable = 1` či Zscaler PAC (`AutoConfigURL`). |
| 🔴 | Červená | Beží `ZSATunnel` alebo je aktívny sieťový adaptér Zscaler – všetka prevádzka ide cez tunel. |

Ak stav nie je zelený a existuje aktívne TCP spojenie na niektorý sledovaný cieľ (doména, subdoména alebo IPv4/IPv6), aplikácia zobrazí upozornenie (s pauzou podľa nastavenia). Kliknutím na upozornenie alebo cez menu ikony je možné Zscaler ukončiť (Kill Switch, vyžaduje UAC).

## Kontextové menu

- aktuálny stav (len na čítanie)
- **Ukončiť Zscaler (Kill Switch)**
- **Nastavenia a zoznam domén...**
- **Spustiť po štarte Windows** (`HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Run`)
- **Ukončiť ZSWatchDog**

## Konfigurácia

`%AppData%\ZSWatchDog\config.json` (vytvorí sa pri prvom spustení):

```json
{
  "CheckIntervalSeconds": 3,
  "ShowNotifications": true,
  "NotificationCooldownMinutes": 5,
  "WatchedTargets": [ "github.com", "chatgpt.com", "gemini.google.com", "192.168.1.1" ]
}
```

## Inštalácia

ZSWatchDog sa inštaluje pre aktuálneho používateľa ako aplikácia na pozadí (nie Windows Service, ten nevie zobraziť ikonu v tray). Netreba práva správcu.

**Odporúčané:** stiahni `ZSWatchDog-Setup-<verzia>.exe` z [Releases](https://github.com/pavolbogdan-soft/ZSWatchDog/releases) a spusti ho. Nainštaluje sa do `%LocalAppData%\Programs\ZSWatchDog` bez práv správcu, pridá odkaz do ponuky Štart, voliteľne autoštart a odinštalátor v *Nastavenia → Aplikácie*. Inštalátor zatiaľ nie je podpísaný, takže Windows SmartScreen pri prvom spustení zobrazí varovanie (*Ďalšie informácie → Spustiť aj tak*).

Alternatíva bez setup.exe (ZIP so skriptami):

1. Stiahni ZIP balíček z [Releases](https://github.com/pavolbogdan-soft/ZSWatchDog/releases) (alebo vlastný build, viď nižšie) a celý ho rozbaľ.
2. Spusti `Install.cmd`. Skopíruje `ZSWatchDog.exe` do `%LocalAppData%\Programs\ZSWatchDog`, pridá odkaz do ponuky Štart, zapne spustenie po prihlásení (`HKCU\...\Run`), zaregistruje aplikáciu v *Nastavenia → Aplikácie* a hneď ju spustí.
   - `Install.cmd -NoAutostart` bez spustenia po prihlásení, `-NoStart` bez okamžitého spustenia, `-Quiet` bez okien.
   - Opätovné spustenie nainštalovanú verziu aktualizuje.
3. Odinštalovanie: *Nastavenia → Aplikácie → ZSWatchDog → Odinštalovať* alebo `Uninstall.cmd` (s `-RemoveConfig` zmaže aj `%AppData%\ZSWatchDog`).

Balíček sa vytvára skriptom `installer/build.ps1`:

| Príkaz | Výsledok |
|---|---|
| `./installer/build.ps1` | `publish/ZSWatchDog-<verzia>-win-x64.zip`, self-contained exe (~70 MB), beží bez nainštalovaného .NET |
| `./installer/build.ps1 -Setup` | navyše `publish/ZSWatchDog-Setup-<verzia>.exe` cez [Inno Setup 6](https://jrsoftware.org/isinfo.php) (`installer/ZSWatchDog.iss`) |
| `./installer/build.ps1 -FrameworkDependent` | `publish/ZSWatchDog-<verzia>-win-x64-fxdependent.zip`, malé exe (~0,2 MB), potrebuje [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) |

## Verzie a releasy

- Verzia je v `<Version>` v `src/ZSWatchDog/ZSWatchDog.csproj`.
- Každý PR musí verziu zvýšiť oproti `main` (štandardne minor: 1.1.0 → 1.2.0). Kontroluje to CI job `version` (`installer/check-version.ps1`).
- Po merge do `main` CI zbuildí a otestuje inštalátor a vytvorí GitHub Release `vX.Y.Z` so setup.exe a oboma ZIPmi. Ponechajú sa len posledné dva releasy (aktuálny + predchádzajúci), staršie sa aj s tagom zmažú.

## Build

Na Windows s .NET 8 SDK:

```powershell
dotnet build ZSWatchDog.sln -c Release
dotnet publish src/ZSWatchDog/ZSWatchDog.csproj -c Release -r win-x64 --self-contained false -o publish
```

Na Linuxe/macOS (len kompilácia, aplikáciu tam nie je možné spustiť) treba pridať `-p:EnableWindowsTargeting=true`.

## Štruktúra

```
src/ZSWatchDog/
├── Program.cs                  # single-instance Mutex, spustenie TrayApplicationContext
├── Models/                     # AppConfig, ZscalerStatus, ZscalerDetectionResult, KillResult
├── Services/                   # ConfigService, ZscalerDetectorService, StartupService
└── UI/                         # TrayApplicationContext, SettingsForm, StatusIcon, NativeMethods
```
