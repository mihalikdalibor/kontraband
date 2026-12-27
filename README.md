# Kontraband

Offroad simulátor zo slovensko-ukrajinského pohraničia. Je rok 2005, večer prší a ty vezieš v obyčajnom červenom sedane náklad cez les, kam také auto nepatrí.

Jadrom hry je boj s terénom: koľaje, blato, sneh, zahrabanie a vyslobodenie navijakom. Trasu si hľadáš podľa papierovej mapy a kompasu.

**Stav:** etapa 2 je hotová, auto jazdí v Godote po skúšobnej dráhe. Nasleduje mäkký terén (blato a koľaje).

## Technológia

- Godot 4.8 (.NET), jazyk C#, kolízie Jolt
- Vlastné fyzikálne jadro auta pri 1000 Hz ako samostatná C# knižnica bez závislosti od Godotu

## Spustenie hry

Treba [Godot 4.8 .NET](https://godotengine.org/download) a .NET SDK 11. Zatiaľ iba Linux.

```bash
./spusti.sh
```

Ak skript Godot nenájde, zadaj cestu: `GODOT=/cesta/ku/godotu ./spusti.sh`.

| Kláves | Funkcia |
|---|---|
| W / S (alebo šípky) | plyn / brzda |
| A / D (alebo šípky) | volant |
| Medzerník | ručná brzda |
| E / Q | radenie hore / dole (R, N, 1 až 5) |
| I | štartér |
| 1 až 7 | rovinka, plocha s klzkou časťou, kopec 20 %, priečny svah 30 %, zráz 45°, poľná cesta, prekážky |
| R | návrat na posledné stanovište |
| C | kamera za autom / z kapoty, pravé tlačidlo myši otáča pohľad |
| F1 | telemetria: otáčky, sily a preklz kolies |
| F2 | ladenie všetkých parametrov za jazdy |
| H, F11, Esc | nápoveda, celá obrazovka, koniec |

Automatická skúška hry bez okna:

```bash
./spusti.sh --headless --fixed-fps 100 -- --selftest
```

## Spustenie testov fyziky

Treba .NET SDK 11. Godot na testy fyziky netreba.

```bash
dotnet test Kontraband.sln
```

Akceptačné testy aj s nameranými hodnotami (zrýchlenie, maximálna rýchlosť, brzdná dráha, státie na svahu, šmyk):

```bash
dotnet test Kontraband.sln --filter FullyQualifiedName~AcceptanceTests --logger "console;verbosity=detailed"
```

Parametre auta sú v [`game/data/vehicles/sedan14.json`](game/data/vehicles/sedan14.json). Každý má uvedený zdroj alebo označenie, že ide o odhad.

## Dokumenty

- [Zadanie](zadanie-offroad-v2.md): cieľ hry, MVP, fyzika, etapy a testy
- [Rozhodnutia a pravidlá projektu](CLAUDE.md)
- [Nápady na neskôr](NAPADY.md)
