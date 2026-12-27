# Kontraband – offroad simulátor zo slovenských lesov

Zadanie: `zadanie-offroad-v2.md` (záväzné). Vizuálna referencia: `referencie/styl-3-realisticky.png`.
Režisér (používateľ) schvaľuje a testuje, Claude vyvíja. Komunikácia, dokumenty a texty v hre sú po slovensky, identifikátory v kóde po anglicky.

**Priority pri spore:** 1. čitateľný boj s terénom, 2. uveriteľná fyzika, 3. 60 FPS, 4. grafika.

## Pravidlá

- Robí sa iba aktuálna etapa (zadanie, časť 11). Nápady mimo nej idú do `NAPADY.md`, neimplementujú sa.
- Každý údaj o aute má v dátovom súbore zdroj alebo označenie odhad.
- Každý parameter pocitu (tuhosť, tlmenie, trenie, citlivosť volantu, mäkkosť blata) je v dátovom súbore a dá sa meniť za jazdy.
- Každý cudzí model, textúra a zvuk sa zapíše do `LICENCIE.md` so zdrojom a licenciou.
- Auto v hre nemá logo ani názov skutočnej značky.
- Repozitár je verejný: žiadne osobné údaje ani tajomstvá v súboroch a commitoch.

## Nástroje (overené 2026-12-27)

- Godot 4.8 stable .NET, nie je v PATH: `~/Downloads/Godot_v4.8-stable_mono_linux_x86_64/Godot_v4.8-stable_mono_linux.x86_64`. Exportné šablóny chýbajú.
- .NET SDK 11.0.101, nainštalovaný iba runtime 11. Hra v Godote 4.8 cieli na `net10.0` (starší cieľ balík GodotSharp odmietne), testy na `net11.0`.
- git 2.34.1, gh prihlásené.

## Príkazy

- `dotnet build Kontraband.sln`: zostavenie, varovania sú chyby
- `dotnet test Kontraband.sln`: všetky testy fyziky, asi 5 s
- `dotnet test Kontraband.sln --filter FullyQualifiedName~AcceptanceTests --logger "console;verbosity=detailed"`: akceptačné testy s nameranými hodnotami

## Štruktúra

- `src/Kontraband.Physics/`: fyzikálne jadro bez závislostí. `Vehicle` je vstupný bod, `Step(0.001)` je jeden krok. `TyreModel` = pneumatika, `DriveSolver` = spojka, trenie motora a brzdy, `Engine`, `Transmission`, `Ground` = povrch zeme (`IGround`), `ParamSet` a `VehicleConfig` = dátový súbor a jeho kontrola.
- `data/vehicles/sedan14.json`: všetky parametre auta, každý má `source` alebo `estimate`.
- `tests/Kontraband.Physics.Tests/`: xUnit testy, pomocník `TestCar.cs`.
- Súradnice ako v Godote: Y hore, −Z dopredu, +X vpravo. Otočenie (heading) aj riadenie sú kladné doprava. V jadre sú `double`.

## Rozhodnutia

| Dátum | Rozhodnutie |
|---|---|
| 2026-12-27 | Režisér schvaľuje plán etapy 1, potom sa ide bez zastavenia po MVP. Testy za volantom (10 až 12) robí režisér. |
| 2026-12-27 | Repozitár je verejný na GitHube. |
| 2026-12-27 | ABS je prepínateľné v dátovom súbore, predvolene vypnuté. |
| 2026-12-27 | Ťažké iterácie píše Sonnet, ostatné Haiku. |
| 2026-12-27 | Pohotovostná hmotnosť 980 kg (plus vodič 75 kg), svetlá výška 155 mm. |
| 2026-12-27 | Plán etapy 1 schválený. Gravitácia na svahu (ťahanie dole, prevrátenie na priečnom svahu) má vlastné testy. |

## Stav etáp

1. Fyzikálne jadro: hotové (2026-12-27)
2. Auto v Godote: –
3. Mäkký terén: –
4. Počasie: –
5. Prostredie: –
6. Prvá misia: –

### Namerané výsledky etapy 1

| Test | Požiadavka | Výsledok |
|---|---|---|
| 1. 0–100 km/h | 10,08 až 12,32 s | 11,39 s |
| 2. Maximálna rýchlosť | 176,7 až 195,3 km/h | 183,3 km/h |
| 3. Brzdenie zo 100 km/h bez ABS | 40 až 45 m | 44,2 m |
| 4. Ručná brzda na 20 % svahu, 60 s | najviac 10 mm | najviac 0,35 mm |
| 5. Prudké zatočenie pri 60, 80 a 110 km/h | šmyk bez prevrátenia | šmyk, náklon najviac 6,2° |
| Plná brzda s ABS / bez ABS | s ABS kratšia | 41,8 m / 45,0 m |

Hranica prevrátenia na priečnom svahu pri ručnej brzde: 39° stojí, 45° sa prevráti (výpočet prototypu).
