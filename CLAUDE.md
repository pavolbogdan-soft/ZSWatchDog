# ZSWatchDog – pravidlá pre Claude

## Git a GitHub
- **Nikdy necommituj ani nepushuj automaticky.** Zmeny iba priprav v pracovnom adresári a ukáž, čo sa zmenilo.
- Commit, push aj otvorenie alebo úprava pull requestu len po výslovnom súhlase vlastníka (Pavol) pre danú zmenu.
- Platí to aj pre opravy padajúceho CI a pripomienky z review: navrhni opravu, počkaj na súhlas.
- Nikdy nepushuj priamo do `main`; zmeny idú cez pull request.
- Popis PR vychádza zo šablóny `.github/pull_request_template.md`. Každý dotknutý Task issue uveď na samostatnom riadku ako `Closes #N`; Feature (epic) zatvor cez `Closes #N` len ak PR dokončuje celý celok, inak `Refs #N`.

## Komunikácia
- Odpovedaj po slovensky.

## Projekt
- .NET 8 Windows Forms tray aplikácia, solution `ZSWatchDog.sln`, projekt `src/ZSWatchDog`.
- Žiadne externé NuGet balíčky ani `.ico` súbory.
- Mimo Windows sa builduje s `-p:EnableWindowsTargeting=true`.
- Inštalačný balíček: `./installer/build.ps1` (viď README).
- Každý PR musí zvýšiť `<Version>` v `src/ZSWatchDog/ZSWatchDog.csproj` oproti `main` (štandardne minor). Po merge CI vytvorí GitHub Release a ponechá len posledné dva.
