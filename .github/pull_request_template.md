## Súvisiace issues

<!--
Kľúčové slovo musí byť anglicky a každé issue na vlastnom riadku,
inak ho GitHub po merge do main nezatvorí.

- Task, ktorý tento PR dokončuje:            Closes #N
- Feature (epic), ak PR dokončuje celý celok: Closes #N
- Feature (epic), ktorý PR dokončuje len čiastočne: Refs #N (nezatvorí ho)
- Bug:                                       Fixes #N
-->

Closes #

## Čo sa mení

-

## Ako bolo otestované

- [ ] `dotnet build ZSWatchDog.sln -c Release -warnaserror` prešiel
- [ ] Vyskúšané v aplikácii (popíš scenár):

## Kontrolný zoznam

- [ ] `<Version>` v `src/ZSWatchDog/ZSWatchDog.csproj` je vyššia ako na `main` (štandardne minor), inak padne check `version`
- [ ] Všetky dotknuté Tasky (a epic, ak je hotový celý) sú vyššie uvedené cez `Closes #N`
- [ ] Žiadne heslá, tokeny ani pracovné údaje v kóde, commitoch ani v popise PR
