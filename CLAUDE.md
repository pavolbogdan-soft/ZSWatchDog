# ZSWatchDog – pravidlá pre Claude

## Git a GitHub
- **Nikdy necommituj ani nepushuj automaticky.** Zmeny iba priprav v pracovnom adresári a ukáž, čo sa zmenilo.
- Commit, push aj otvorenie alebo úprava pull requestu len po výslovnom súhlase vlastníka (Pavol) pre danú zmenu.
- Platí to aj pre opravy padajúceho CI a pripomienky z review: navrhni opravu, počkaj na súhlas.
- Nikdy nepushuj priamo do `main`; zmeny idú cez pull request.
- Popis PR vychádza zo šablóny `.github/pull_request_template.md`. Každý dotknutý Task issue uveď na samostatnom riadku ako `Closes #N`; Feature (epic) zatvor cez `Closes #N` len ak PR dokončuje celý celok, inak `Refs #N`.

## Komunikácia
- Odpovedaj po slovensky.

## Postup pri novej funkcii
- Novú funkciu začínaj UI prototypom (klikateľné obrazovky, pokojne s natvrdo zadanými dátami), aby Pavol videl, čo robíme. Logiku a testy dopĺňaj až potom, nie logiku bez UI.
- Pri delení epicu na PR ide UI prototyp ako prvý; k PR pridaj screenshoty.

## Projekt
- .NET 8 Windows Forms tray aplikácia, solution `ZSWatchDog.sln`, projekt `src/ZSWatchDog`.
- Žiadne externé NuGet balíčky ani `.ico` súbory.
- Mimo Windows sa builduje s `-p:EnableWindowsTargeting=true`.
- Inštalačný balíček: `./installer/build.ps1` (viď README).
- Každý PR musí zvýšiť `<Version>` v `src/ZSWatchDog/ZSWatchDog.csproj` oproti `main` podľa [Semantic Versioning](https://semver.org/lang/cs/):
  - **Patch** (X.Y.**Z**) je štandard: opravy a drobné zmeny. Check `version` navrhuje patch.
  - **Minor** (X.**Y**.0) pri novej funkcii.
  - **Major** (**X**.0.0) pri breaking change: zmena správania alebo ovládania, nekompatibilné uložené dáta či nastavenia, odstránená funkcia.
- Po merge CI vytvorí GitHub Release a ponechá len posledné dva.
