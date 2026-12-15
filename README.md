# ZSWatchDog

Ľahká Windows aplikácia (.NET 8, Windows Forms) bez hlavného okna, ktorá beží v System Tray a semaforovou ikonkou ukazuje stav Zscaleru:

| Ikona | Stav | Význam |
|---|---|---|
| 🟢 | Zelená | Zscaler nebeží, nie je aktívny jeho adaptér ani proxy. |
| 🟡 | Žltá | Tunel nebeží, ale beží `ZSATray` / `ZSAService` / `ZSAUpdater`, alebo je zapnuté `ProxyEnable = 1` či Zscaler PAC (`AutoConfigURL`). |
| 🔴 | Červená | Beží `ZSATunnel` alebo je aktívny sieťový adaptér Zscaler – všetka prevádzka ide cez tunel. |

Ak stav nie je zelený a existuje aktívne TCP spojenie na niektorý sledovaný cieľ (doména, subdoména alebo IPv4/IPv6), aplikácia zobrazí upozornenie (s pauzou podľa nastavenia). Kliknutím na upozornenie alebo cez menu ikony je možné Zscaler ukončiť (Kill Switch, vyžaduje UAC).

## Cez tunel / mimo tunela

Aplikácia pri každej kontrole pasívne (len čítaním tabuľky TCP spojení, zoznamu adaptérov a smerovacej tabuľky, nič neblokuje ani neposiela) zaradí každý sledovaný cieľ do jednej skupiny:

| Skupina | Kedy |
|---|---|
| **Cez Zscaler tunel** | aktívne spojenia na cieľ idú cez virtuálny adaptér Zscaler (bez spojenia: smerovacia tabuľka vedie cez tento adaptér) |
| **Mimo tunela** | spojenia idú cez iný adaptér, alebo Zscaler vôbec nebeží |
| **Neurčené** | Zscaler beží bez virtuálneho adaptéra (filter driver / PAC proxy), takže adaptér nič nehovorí; zlyhal DNS preklad; alebo časť spojení ide cez tunel a časť mimo |

Upozornenie na aktívne spojenie sa zobrazuje len pre ciele s aktívnym spojením, ktoré nie sú v skupine *Mimo tunela*, a pri každom cieli uvádza jeho skupinu (napr. `github.com (cez tunel)`). Okno **Prehľad cieľov** ukazuje pre každý cieľ počet spojení, adaptér, IP adresy, poslednú zmenu trasy a dôvod zaradenia; v menu je súhrnný riadok.

### Stav cieľov v nastaveniach

Okno **Nastavenia a zoznam domén** zobrazuje pod zoznamom domén tabuľku s aktuálnym stavom každého sledovaného cieľa, v poradí ako sú zapísané:

- **cez tunel** (červená), **mimo tunela** (zelená), **neurčené** (oranžová) = posledný potvrdený stav (rovnaké pravidlo ako pri upozornení na zmenu trasy, 2 kontroly); ak posledná kontrola videla inú trasu, ktorá ešte nie je potvrdená, je to uvedené ako *(overuje sa: …)*,
- **neznámy** (sivá) = cieľ ešte nebol skontrolovaný (hneď po štarte) alebo bol práve dopísaný a skontroluje sa až po *Uložiť*,
- ďalej počet aktívnych spojení a čas poslednej zmeny trasy; tooltip riadku ukazuje dôvod zaradenia.

Tabuľka sa obnovuje po každej kontrole, aj keď je okno otvorené, a pri písaní do zoznamu domén hneď ukazuje pridané alebo odobraté ciele.

### Upozornenie na zmenu trasy

Keď sledovaný cieľ prejde do inej skupiny (napr. *mimo tunela → cez tunel* po zapnutí Zscaleru alebo *cez tunel → neurčené*), aplikácia zobrazí jedno súhrnné upozornenie so zoznamom zmenených cieľov:

- zmena sa počíta, až keď ju potvrdia **2 po sebe idúce kontroly** (krátke výkyvy, napr. výpadok DNS, sa nehlásia); prvá kontrola po štarte alebo po pridaní cieľa len nastaví východiskový stav,
- tieto upozornenia nepodliehajú pauze medzi upozorneniami (každá zmena sa ohlási raz), ale pauzu reštartujú, aby hneď po nich nevyskočilo upozornenie na spojenie,
- ak cieľ prešiel do tunela alebo do *neurčené* a Zscaler beží, kliknutie ponúkne Kill Switch; inak (napr. všetko *mimo tunela*) otvorí Prehľad cieľov,
- dajú sa vypnúť v nastaveniach (*Upozorniť aj na zmenu trasy cieľa*, `NotifyRouteChanges`).

### História detekcií

Aplikácia si lokálne ukladá históriu udalostí s časovou značkou, takže sa dá spätne zistiť, kedy a ktorý cieľ išiel cez tunel, mimo tunela alebo bol neurčený. Zaznamenáva sa:

| Udalosť | Kedy |
|---|---|
| **východiskový stav** | prvé zaradenie cieľa po štarte aplikácie alebo po jeho pridaní do zoznamu |
| **zmena trasy** | potvrdená zmena skupiny (rovnaké pravidlo ako pri upozornení, 2 kontroly) |
| **nové spojenie** | cieľ získal aktívne TCP spojenie (predtým žiadne); rovnaký cieľ s rovnakou trasou najviac raz za 5 minút |
| **zmena stavu Zscaleru** | zmena semafora (zelená / žltá / červená) |

Každý záznam obsahuje čas, cieľ, trasu, počet spojení a stav Zscaleru. Ukladajú sa len udalosti, nie každá kontrola, takže súbor ostáva malý.

- História je v `%AppData%\ZSWatchDog\history.jsonl` (jeden JSON záznam na riadok), nikam sa neposiela.
- Uchováva sa podľa nastavenia *Uchovať históriu detekcií* (`HistoryRetentionDays`, predvolene 30 dní, max. 365, `0` = vypnuté); najviac 20 000 záznamov.
- Okno **História detekcií** (menu ikony, tlačidlo *História...* alebo dvojklik na cieľ v Prehľade cieľov) zobrazuje záznamy od najnovších s filtrom podľa cieľa a typu udalosti; riadky, kde cieľ išiel cez tunel, sú červené. Tlačidlami sa dá otvoriť priečinok so súborom alebo históriu vymazať.

## Kontextové menu

- aktuálny stav (len na čítanie)
- súhrn cieľov: cez tunel / mimo / neurčené (len na čítanie)
- **Prehľad cieľov (cez tunel / mimo)...**
- **História detekcií...**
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
  "NotifyRouteChanges": true,
  "NotificationCooldownMinutes": 5,
  "HistoryRetentionDays": 30,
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
├── Models/                     # AppConfig, ZscalerStatus, ZscalerDetectionResult, KillResult, TargetRoute, TargetObservation
├── Services/                   # ConfigService, ZscalerDetectorService, StartupService, IpHelperNative
└── UI/                         # TrayApplicationContext, SettingsForm, TargetsOverviewForm, StatusIcon, NativeMethods
```
