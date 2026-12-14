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
