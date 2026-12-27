# Kontraband

Offroad simulátor zo slovensko-ukrajinského pohraničia. Je rok 2005, večer prší a ty vezieš v obyčajnom červenom sedane náklad cez les, kam také auto nepatrí.

Jadrom hry je boj s terénom: koľaje, blato, sneh, zahrabanie a vyslobodenie navijakom. Trasu si hľadáš podľa papierovej mapy a kompasu.

**Stav:** etapa 1 (fyzikálne jadro auta) je hotová a overená automatickými testami. Hrateľná verzia vzniká v etape 2.

## Technológia

- Godot 4.8 (.NET), jazyk C#, kolízie Jolt
- Vlastné fyzikálne jadro auta pri 1000 Hz ako samostatná C# knižnica bez závislosti od Godotu

## Spustenie testov

Treba .NET SDK 11. Godot na testy fyziky netreba.

```bash
dotnet test Kontraband.sln
```

Akceptačné testy aj s nameranými hodnotami (zrýchlenie, maximálna rýchlosť, brzdná dráha, státie na svahu, šmyk):

```bash
dotnet test Kontraband.sln --filter FullyQualifiedName~AcceptanceTests --logger "console;verbosity=detailed"
```

Parametre auta sú v [`data/vehicles/sedan14.json`](data/vehicles/sedan14.json). Každý má uvedený zdroj alebo označenie, že ide o odhad.

## Dokumenty

- [Zadanie](zadanie-offroad-v2.md): cieľ hry, MVP, fyzika, etapy a testy
- [Rozhodnutia a pravidlá projektu](CLAUDE.md)
- [Nápady na neskôr](NAPADY.md)
