# ZSWatchDog

Ľahká Windows aplikácia (.NET 8, Windows Forms) bez hlavného okna, ktorá beží v System Tray a semaforovou ikonkou ukazuje stav Zscaleru:

| Ikona | Stav | Význam |
|---|---|---|
| 🟢 | Zelená | Zscaler nebeží, nie je aktívny jeho adaptér ani proxy. |
| 🟡 | Žltá | Tunel nebeží, ale beží `ZSATray` / `ZSAService` / `ZSAUpdater`, alebo je zapnuté `ProxyEnable = 1` či Zscaler PAC (`AutoConfigURL`). |
| 🔴 | Červená | Beží `ZSATunnel` alebo je aktívny sieťový adaptér Zscaler – tunel je aktívny. Hovorí o Zscaleri ako celku; ktoré ciele idú cez tunel a ktoré výnimkou (bypass) priamo, ukazujú skupiny cieľov nižšie. |

Ak stav nie je zelený a existuje aktívne TCP spojenie na niektorý sledovaný cieľ (doména, subdoména alebo IPv4/IPv6), aplikácia zobrazí upozornenie (s pauzou podľa nastavenia). Kliknutím na upozornenie alebo cez menu ikony je možné Zscaler ukončiť (Kill Switch, vyžaduje UAC).

## Cez tunel / mimo tunela

Aplikácia pri každej kontrole pasívne (len čítaním tabuľky TCP spojení, zoznamu adaptérov a smerovacej tabuľky, nič neblokuje ani neposiela) zaradí každý sledovaný cieľ do jednej skupiny:

| Skupina | Kedy |
|---|---|
| **Cez Zscaler tunel** | aktívne spojenia na cieľ idú cez virtuálny adaptér Zscaler (bez spojenia: smerovacia tabuľka vedie cez tento adaptér) |
| **Mimo tunela** | spojenia idú cez iný adaptér, alebo Zscaler vôbec nebeží |
| **Zachytené Zscalerom** | Zscaler ovládač (Z-Tunnel 2.0, bez virtuálneho adaptéra) odovzdal spojenia na cieľ agentovi `ZSATunnel`, takže ich Zscaler na počítači vidí; či ich pošle do firemného cloudu alebo výnimkou priamo, sa zistiť nedá (pozri nižšie) |
| **Neurčené** | Zscaler beží bez virtuálneho adaptéra a nedá sa to overiť (pozri nižšie); zlyhal DNS preklad; alebo časť spojení ide cez tunel a časť mimo |

### Zscaler bez virtuálneho adaptéra

Ak Zscaler beží (`ZSATunnel`), ale nemá virtuálny adaptér, adaptér o tuneli nič nehovorí. Aplikácia vtedy použije iné dôkazy (len čítaním tabuľky TCP/UDP soketov s ID procesov a nastavení proxy, bez administrátorských práv):

**Režim ovládača (WFP, Z-Tunnel 2.0).** Ovládač Zscaleru presmeruje spojenie aplikácie na lokálny port `ZSATunnel` (napr. 9000); v tabuľke spojení to vidno ako dvojicu aplikácia → IP cieľa:443 a `ZSATunnel` port 9000 ↔ IP cieľa:lokálny port aplikácie. `ZSATunnel` potom otvorí vlastné spojenie na IP cieľa, a to **aj pri cieli, ktorý ide cez tunel** (overené na ip.zscaler.com) – zabalenie do tunela prebieha pod úrovňou soketov. Z tabuľky spojení sa preto nedá zistiť, či `ZSATunnel` cieľ tuneluje alebo púšťa výnimkou (bypass) priamo, Isté je len to, že spojenie dostal Zscaler, preto:

- cieľ, ktorého všetky aktívne spojenia ovládač presmeroval na `ZSATunnel` → **zachytené Zscalerom** (fialová),
- cieľ bez aktívneho spojenia → **zachytené Zscalerom** s poznámkou *predpoklad*, ak ovládač práve presmerúva všetky spojenia ostatných aplikácií do internetu (vlastné procesy Zscaleru `ZSA*` a lokálna sieť sa nepočítajú); inak **neurčené** a poznámka uvedie, ktoré procesy presmerované neboli,
- cieľ v lokálnej sieti bez spojenia, alebo cieľ, ktorého spojenia boli presmerované len sčasti → **neurčené**.

Rozlíšiť tunel od výnimky sa nedá ani overením certifikátu: firma nemusí robiť SSL inšpekciu (overené – aj ip.zscaler.com, ktorý ide cez tunel, mal originálny certifikát). Spoľahlivo to vie len stránka ip.zscaler.com (pre seba samu) alebo správca Zscaleru.

**Režim proxy / PAC.** Systémový proxy alebo PAC skript sa vyhodnotí cez WinHTTP (rovnako ako v prehliadači). Ak posiela cieľ na Zscaler proxy (lokálny port `ZSATunnel` alebo hostiteľ `*zscaler*`) a nič sa nepripája priamo na IP cieľa → **cez tunel**; ak `ZSATunnel` nebeží a PAC povie DIRECT → **mimo tunela**.

**Ďalej:** DNS vráti syntetickú IP `100.64.0.0/10` (Zscaler Private Access) → **cez tunel**; `ZSATunnel` nemá žiadne spojenie mimo počítača → **mimo tunela**. Vo všetkých ostatných prípadoch aplikácia radšej povie **neurčené** s dôvodom, než aby tipovala. UDP spojenia (QUIC/HTTP3) aplikácia nevyhodnocuje, hodnotí len TCP.

Dôvod zaradenia je v stĺpci *Poznámka* v Prehľade cieľov a od verzie 1.7.0 aj v histórii.

Upozornenie na aktívne spojenie sa zobrazuje len pre ciele s aktívnym spojením, ktoré nie sú v skupine *Mimo tunela*, a pri každom cieli uvádza jeho skupinu (napr. `github.com (cez tunel)`). Okno **Prehľad cieľov** ukazuje pre každý cieľ počet spojení, adaptér, IP adresy, poslednú zmenu trasy a dôvod zaradenia; v menu je súhrnný riadok.

### Stav cieľov v nastaveniach

Okno **Nastavenia a zoznam domén** zobrazuje pod zoznamom domén tabuľku s aktuálnym stavom každého sledovaného cieľa, v poradí ako sú zapísané:

- **cez tunel** (červená), **zachytené Zscalerom** (fialová), **mimo tunela** (zelená), **neurčené** (oranžová) = posledný potvrdený stav (rovnaké pravidlo ako pri upozornení na zmenu trasy, 2 kontroly); ak posledná kontrola videla inú trasu, ktorá ešte nie je potvrdená, je to uvedené ako *(overuje sa: …)*,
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
- Okno **História detekcií** (menu ikony, tlačidlo *História...* alebo dvojklik na cieľ v Prehľade cieľov) zobrazuje záznamy od najnovších s filtrom podľa cieľa a typu udalosti a so stĺpcom *Dôvod* (prečo bol cieľ takto zaradený; staršie záznamy ho nemajú); farebný pásik vľavo a farba stĺpca *Trasa* ukazujú trasu (cez tunel červená, zachytené fialová, mimo tunela zelená, neurčené oranžová), pri zmene stavu Zscaleru farba stĺpca *Zscaler* nový stav. Pod zoznamom je karta **Detail vybraného záznamu** v štýle info bubliny widgetu: cieľ s farebným štítkom trasy, vysvetlenie trasy, čas, udalosť, trasa, počet spojení a stav Zscaleru a dôvod zaradenia rozpísaný po bodoch (pri širokom okne vedľa seba; pri viacerých vybraných riadkoch sa zobrazí ten s fokusom; výšku karty mení deliaca čiara; Ctrl+C alebo pravé tlačidlo skopíruje záznam ako text). Tlačidlami sa dá otvoriť priečinok so súborom alebo históriu vymazať.

### Export do CSV/JSON

Okná **Prehľad cieľov** a **História detekcií** majú tlačidlo *Exportovať...*, ktoré uloží údaje do súboru, ktorý si vyberiete (nikam sa neposielajú):

- Prehľad cieľov exportuje všetky sledované ciele (trasa, spojenia, adaptér, IP adresy, posledná zmena trasy, poznámka).
- História exportuje všetky záznamy podľa aktuálneho filtra (aj nad limit 5 000 zobrazených riadkov), od najnovších, vrátane stĺpca *Dôvod*.
- **CSV** je v UTF-8 s BOM, aby Excel správne zobrazil diakritiku; oddeľovač je oddeľovač zoznamu z nastavení Windows (pre slovenské nastavenie `;`). Hodnoty s oddeľovačom, úvodzovkami alebo zalomením riadku sú v úvodzovkách.
- **JSON** (UTF-8 bez BOM) obsahuje čas exportu, verziu aplikácie, pri histórii použitý filter a strojovo čitateľné hodnoty (časy v ISO 8601 s časovým pásmom, trasy a stavy ako `ThroughTunnel`, `Red`…) spolu so slovenskými textami.

### Plávajúci widget (POC)

Položka menu **Plávajúci widget** zapne malé okno, ktoré je vždy navrchu nad ostatnými oknami. Okno neberie fokus, nie je na paneli úloh a obnovuje sa pri každej kontrole.

- 1. riadok: čo stav Zscaleru znamená, napr. *Zscaler sleduje prevádzku*, *Zscaler čiastočne zapnutý*, *Zscaler vypnutý, nič nesleduje* (farebná bodka ako ikona v tray).
- 2. riadok: počty cieľov **sledované** (idú cez Zscaler tunel, Zscaler ich vidí, červená), **nesledované** (idú priamo mimo Zscaleru, zelená) a **neurčené** (nedá sa zistiť, oranžová); v režime ovládača Zscaleru aj **zachytené** (Zscaler spojenie na počítači zachytil, či ide do firemného cloudu, nevedno, fialová), len ak také ciele sú.
- ďalej všetky ciele zo zoznamu, vpravo ich stav a pri aktívnom spojení aj počet spojení (napr. *sledované · 3*). Najprv sú ciele so spojením, ostatné sú stlmené so stavom podľa DNS a smerovania. V oboch skupinách sú najprv sledované, potom zachytené, potom neurčené, potom nesledované. Naraz je vidno 12 cieľov, ďalšie sa posúvajú **kolieskom myši**.
- **Prejdenie myšou** otvorí info bublinu s podrobnosťami: pri Zscaleri vysvetlenie stavu, čas kontroly, indikátory a adaptér, pri cieli farebný štítok stavu, spojenia, adaptér, IP adresy, poslednú zmenu trasy a **dôvod zaradenia**. Bublina má zaoblené rohy a komiksový zobáčik, ktorý ukazuje na riadok alebo krúžok, ku ktorému patrí. Začína na hrane widgetu (pri zozname a vertikálnom páse vedľa neho na strane s viac miesta, pri horizontálnom páse nad ním alebo pod ním), je zarovnaná k riadku pod myšou a nikdy nevyjde mimo obrazovky.
- **Šípka vpravo hore** prepína medzi rozbaleným zoznamom a **kompaktným pásom** (hrubý len 24 px): v páse je bodka stavu Zscaleru a za ňou pre každý cieľ malý farebný krúžok s iniciálami (`youtube.com` → *Yo*, `chat.google.com` → *CG*, IP adresa → *IP*). Plný krúžok má aktívne spojenie, priesvitný nie. Prejdenie myšou a dvojklik fungujú rovnako ako v zozname; pri viac ako 20 cieľoch sa pás posúva kolieskom myši.
- Pás pustený blízko **ľavého alebo pravého** okraja obrazovky (do 40 px) sa otočí **na výšku** a prilepí sa k okraju (šípka je potom dole); pri **hornom alebo dolnom** okraji sa otočí **na šírku**. V rohu rozhoduje bližší okraj, inde si pás nechá doterajšiu orientáciu.
- **Ťahanie** ľavým tlačidlom presunie okno (poloha sa uloží), **dvojklik** otvorí prehľad cieľov (na riadku cieľa jeho históriu), **pravé tlačidlo** otvorí menu aplikácie.

Zapnutie, režim a poloha sa ukladajú do `config.json` (`ShowFloatingWidget`, `FloatingWidgetCompact`, `FloatingWidgetVertical`, `FloatingWidgetX`, `FloatingWidgetY`). Ak uložená poloha nie je na žiadnej obrazovke (napr. po odpojení monitora), widget sa zobrazí v pravom dolnom rohu hlavnej obrazovky.

### Vzhľad

Všetky okná (prehľad cieľov, história, nastavenia, widget a jeho bublina, menu ikony) majú jeden tmavý vzhľad odvodený od info bubliny widgetu. Farby, písma a rozostupy sú na jednom mieste v `UI/Theme.cs` (paleta `ThemePalette`), takže sa neskôr dajú pridať ďalšie témy (svetlá, podľa systému):

- tmavé pozadie okna, obsah na kartách a v zoznamoch s jemným orámovaním, zaoblené rohy kariet,
- stav ako farebný pásik vľavo, bodka alebo štítok (cez tunel červená, zachytené fialová, mimo tunela zelená, neurčené oranžová; Zscaler červená / žltá / zelená ako ikona),
- nadpisy sekcií malým písmom VEĽKÝMI PÍSMENAMI, popisy a pomocné texty tlmenou farbou,
- ploché tlačidlá, hlavná akcia dialógu (*Uložiť*) vo farbe zvýraznenia, tmavé zoznamy, rozbaľovacie polia, tooltipy, menu a titulný pruh okna.

Systémové dialógy (výber súboru pri exporte, potvrdenia) ostávajú v štýle Windows.

## Kontextové menu

- aktuálny stav (len na čítanie)
- súhrn cieľov: cez tunel / zachytené (ak sú) / mimo / neurčené (len na čítanie)
- **Prehľad cieľov (cez tunel / mimo)...**
- **História detekcií...**
- **Plávajúci widget** (zapnúť / vypnúť)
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
  "IncludeDefaultTargets": true,
  "WatchedTargets": [ "intranet.example.com" ],
  "ShowFloatingWidget": false,
  "FloatingWidgetCompact": false,
  "FloatingWidgetVertical": false,
  "FloatingWidgetX": null,
  "FloatingWidgetY": null
}
```

Sledované ciele = **predvolené ciele aplikácie** (ak `IncludeDefaultTargets` je `true`) **+ vlastné ciele** z `WatchedTargets`, bez duplicít (porovnanie bez ohľadu na veľkosť písmen). Predvolené ciele sú v kóde (`AppConfig.DefaultTargets`) a do `config.json` sa neukladajú, takže nová verzia aplikácie ich môže rozšíriť aj existujúcim používateľom: `github.com`, `chatgpt.com`, `gemini.google.com`, `claude.ai`, `api.anthropic.com`, `youtube.com`, `facebook.com`, `instagram.com`, `web.whatsapp.com`, `messenger.com`, `viber.com`, `slack.com`, `app.slack.com`, `chat.google.com`, `messages.google.com`, `192.168.1.1`.

V Nastaveniach sa predvolené ciele zapínajú zaškrtávacím políčkom *Sledovať aj predvolené ciele aplikácie* (zoznam je v jeho tooltipe); textové pole obsahuje len vlastné ciele a tabuľka stavov ukazuje pri každom cieli zdroj (*predvolený* / *vlastný*). Config zo staršej verzie (bez `IncludeDefaultTargets`) sa pri načítaní prevedie: predvolené ciele sa z `WatchedTargets` odstránia a políčko sa zapne, takže sa nič nestratí. Spojenia sa k cieľu párujú podľa IP adries zadaného názvu, jeho `www.` verzie a subdomén, ktoré má Windows práve v DNS cache (`ipconfig /displaydns`), najviac 25 na cieľ. Napr. pre `youtube.com` sa počítajú aj spojenia na `www.youtube.com` alebo `m.youtube.com`, nie však na iné domény ako `googlevideo.com` (tie treba pridať ako vlastný cieľ). Spojenia cez QUIC (UDP) sa nepočítajú.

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
- Každý PR musí verziu zvýšiť oproti `main` (štandardne patch: 1.1.0 → 1.1.1, nová funkcia = minor: 1.2.0, breaking change = major: 2.0.0). Kontroluje to CI job `version` (`installer/check-version.ps1`).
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
├── Services/                   # ConfigService, ZscalerDetectorService, StartupService, IpHelperNative, SocketTableNative, SystemProxyResolver, ExportService
└── UI/                         # TrayApplicationContext, SettingsForm, TargetsOverviewForm, DetectionHistoryForm, FloatingWidgetForm, InfoPopupForm, ExportDialog, StatusIcon, NativeMethods
                                # Theme (paleta, písma, štýl ovládacích prvkov), InfoCardRenderer + InfoCardView (karta ako bublina), ThemedListView, ThemedComboBox
```
