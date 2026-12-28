# Kontraband

Offroad simulátor zo slovensko-ukrajinského pohraničia. Je rok 2005, večer prší a ty vezieš v obyčajnom červenom sedane náklad cez les, kam také auto nepatrí.

Jadrom hry je boj s terénom: koľaje, blato, sneh, zahrabanie a vyslobodenie navijakom. Trasu si hľadáš podľa papierovej mapy a kompasu.

**Stav:** hotové je fyzikálne jadro, auto, mäkký terén, vzhľad lesa, voľba kvality grafiky a jazda mimo cesty. Auto jazdí po lesnej ceste aj medzi stromami: zabára sa, vyrýva koľaje, špiní sa, prechádza cez kmene, pne a kamene, dá sa zakopať v blate aj v lesnej mokradi a vytiahnuť navijakom alebo nižším tlakom v pneumatikách. Nasleduje počasie, kabína a voda, celý postup je v [pláne](PLAN.md).

## Technológia

- Godot 4.8 (.NET), jazyk C#, kolízie Jolt
- Vlastné fyzikálne jadro auta pri 1000 Hz ako samostatná C# knižnica bez závislosti od Godotu

## Spustenie hry

Treba [Godot 4.8 .NET](https://godotengine.org/download) a .NET SDK 11. Zatiaľ iba Linux.

```bash
./spusti.sh
```

Ak skript Godot nenájde, zadaj cestu: `GODOT=/cesta/ku/godotu ./spusti.sh`.

Pri prvom spustení sa importujú modely a textúry, preto trvá dlhšie. Model auta nie je v repozitári, lebo sa nedá overiť jeho pôvod ([LICENCIE.md](LICENCIE.md)); bez neho má hra jednoduché auto s rovnakou fyzikou.

| Kláves | Funkcia |
|---|---|
| W / S (alebo šípky) | plyn / brzda |
| A / D (alebo šípky) | volant |
| Medzerník | ručná brzda |
| E / Q | radenie hore / dole (R, N, 1 až 5) |
| I | štartér |
| 1 až 7 | rovinka, plocha s klzkou časťou, kopec 20 %, priečny svah 30 %, zráz 45°, poľná cesta, prekážky |
| 8, 9, 0 | lesná cesta, mokrá lúka, blatová jama |
| R | návrat na posledné stanovište |
| V / F (podržať) | upustiť / dofúkať pneumatiky, iba v stoji |
| Ľavé tlačidlo myši na strom | pripne navijak a začne navíjať, strom musí byť do 5 m od háku |
| N / X | navíjanie zapne a zastaví / odhákne navijak |
| F5 | zarovná terén a postaví zvalené stromy |
| C | kamera za autom / z kapoty, pravé tlačidlo myši otáča pohľad |
| L | svetlomety (zadné svetlá svietia aj pri brzdení) |
| F1 | telemetria: otáčky, sily a preklz kolies |
| F2 | ladenie všetkých parametrov za jazdy |
| F3 | kvalita grafiky: nízka, stredná, vysoká, ultra (uloží sa) |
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

Akceptačné testy aj s nameranými hodnotami (zrýchlenie, maximálna rýchlosť, brzdná dráha, státie na svahu, šmyk, zaborenie, koľaje, zakopanie a navijak):

```bash
dotnet test Kontraband.sln --filter FullyQualifiedName~AcceptanceTests --logger "console;verbosity=detailed"
```

Parametre auta sú v [`game/data/vehicles/sedan14.json`](game/data/vehicles/sedan14.json). Povrchy a mäkká zem sú v [`game/data/surfaces.json`](game/data/surfaces.json), ovládanie, kamera a zvuk v [`game/data/driver.json`](game/data/driver.json), svetlo, hmla, farby, tráva a vietor v [`game/data/look.json`](game/data/look.json), úrovne grafiky v [`game/data/quality.json`](game/data/quality.json). Každý parameter má uvedený zdroj alebo označenie, že ide o odhad.

## Dokumenty

- [Zadanie](zadanie-offroad-v2.md): cieľ hry, MVP, fyzika, etapy a testy
- [Rozhodnutia a pravidlá projektu](CLAUDE.md)
- [Plán ďalšieho vývoja](PLAN.md)
- [Čo treba vyskúšať za volantom](TESTOVANIE.md)
- [Licencie cudzích modelov, textúr a zvukov](LICENCIE.md)
- [Nápady na neskôr](NAPADY.md)
