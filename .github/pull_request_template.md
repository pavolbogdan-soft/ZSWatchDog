## Súvisiace issues

<!--
Čísla doplní automaticky workflow „PR issues“ z názvu PR, názvu vetvy
(napr. feature/43-historia) a commit správ (napr. „Refs #43“):
- otvorený Task:                              Closes #N
- Feature (epic), nadradený epic Tasku
  alebo už zatvorené issue:                   Refs #N
Ručne dopíš, čo v commitoch nie je, každé na vlastnom riadku.
Feature (epic), ktorý PR dokončuje celý:      Closes #N (ručne)
Bug:                                          Fixes #N
Ak issue nemá zatvoriť, napíš ho ručne ako „Refs #N“.
-->

## Čo sa mení

-

## Ako bolo otestované

- [ ] `dotnet build ZSWatchDog.sln -c Release -warnaserror` prešiel
- [ ] Vyskúšané v aplikácii (popíš scenár):

## Kontrolný zoznam

- [ ] `<Version>` v `src/ZSWatchDog/ZSWatchDog.csproj` je vyššia ako na `main` (štandardne patch, nová funkcia = minor, breaking change = major), inak padne check `version`
- [ ] Workflow „PR issues“ doplnil správne Tasky (`Closes #N`); epic, ak je hotový celý, je zatvorený ručne
- [ ] Žiadne heslá, tokeny ani pracovné údaje v kóde, commitoch ani v popise PR
