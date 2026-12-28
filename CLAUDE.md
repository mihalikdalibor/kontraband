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

- `./spusti.sh`: zostaví a spustí hru (iná cesta ku Godotu: premenná `GODOT`)
- `./spusti.sh --headless --fixed-fps 100 -- --selftest`: automatická skúška hry bez okna, asi 40 s, kód 0 = v poriadku
- `./spusti.sh -- --shot snimka.png <stanica 1–10> <sekundy> [jazda] [vlavo|vpravo] [kapota|predok] [telemetria] [ladenie] [pomoc] [navijak] [svetla] [nizka|stredna|vysoka|ultra]`: snímka z hry (bez slova stredná kvalita)
- `dotnet build Kontraband.sln`: zostavenie, varovania sú chyby
- `dotnet test Kontraband.sln`: všetky testy fyziky, asi 8 s
- `dotnet test Kontraband.sln --filter FullyQualifiedName~AcceptanceTests --logger "console;verbosity=detailed"`: akceptačné testy s nameranými hodnotami

## Štruktúra

- `src/Kontraband.Physics/`: fyzikálne jadro bez závislostí. `Vehicle` je vstupný bod, `Step(0.001)` je jeden krok. `TyreModel` = pneumatika, `DriveSolver` = spojka, trenie motora a brzdy, `Engine`, `Transmission`, `Ground` = povrch zeme (`IGround`), `ParamSet` a `VehicleConfig` = dátový súbor a jeho kontrola.
- Mäkká zem v jadre: `DeformableGround` = pôvodná mriežka 1 m a jemné bloky 4 × 4 m s bunkou 6,25 cm (zmena výšky, stlačenie, rozbahnenie), `SoilConfig` a `SoilState` = vlastnosti zeme podľa vlhkosti, `WheelSoil` = koleso na mäkkej zemi (stĺpiky pod kolesom; `.Deform` = odtlačok, hrabanie, valy), `Vehicle.Soft` = tlak v pneumatikách a odtlačok, `Vehicle.Body` = spodok auta na zemi, `Winch` = navijak, `DirtModel` = koľko špiny je na aute. `Obstacles` = kmene, pne a kamene pod kolesami (`ObstacleField`, elipsoid, valec, kváder); koleso ich číta ako vrch zeme bez mäkkosti, `Undergrowth.SolidShape` je jeden opis pre jadro aj Jolt.
- `src/Kontraband.Physics/` ďalej obsahuje `GridGround` (výšková mriežka s trením), `Controls` (postupný nábeh ovládania), `WindField` (vietor s poryvmi) a `Audio` (syntéza zvuku), všetko bez Godotu.
- `game/`: projekt Godot, scéna sa skladá v kóde (`scripts/Main.cs`). `CarBody` = väzba jadra na Jolt, `TestTrack` = skúšobná dráha a stanice, `ChaseCamera`, `CarVisual`, `Hud`, `TelemetryPanel`, `TuningStore` a `TuningPanel` = ladenie za jazdy, `CarAudio`, `SelfTest`. Les a blato: `ForestArea` = tvar lesa, cesta, blatové jamy, mokrade (`Wetlands`, miesta vybrané skúšobnými jazdami, z ktorých sa auto dá vyslobodiť) a miesta stromov, `TreeStand` = stromy, `TerrainView` a `shaders/` = vykreslenie zeme z jadra, `WinchControl` = ovládanie navijaka, `MudSpray` = hrudky, `SelfTest.Soil` = skúšky blata. Vzhľad: `SceneLook` = svetlo, obloha, hmla a farby z `look.json`, `GrassField` = tráva okolo kamery, `Undergrowth` = podrast, kamene a pne, `TreeSpecies` = druhy a modely stromov, `CarModel` = model auta (materiály podľa mena plochy), `CarLights` = svetlomety a zadné svetlá, `FallingLeaves` = lístie, `SelfTest.Look` = skúšky vzhľadu. Kvalita: `GraphicsQuality` = úrovne z `quality.json` a uložená voľba (F3), každý odberateľ má `ApplyQuality`. Živý les: `Wind` posiela vietor z jadra (`WindField`) do globálnych uniforiem, `shaders/wind.gdshaderinc` ich používa pre trávu, podrast, stromy a lístie (výpočet poryvu musí ostať rovnaký ako v `WindField.SpeedAt`), `FogPatches` = hmla v pásoch, `WheelBlur` = rozmazané disky.
- `game/data/`: `vehicles/sedan14.json` (auto), `driver.json` (klávesnica, kamera, zvuk), `look.json` (svetlo, hmla, farby, tráva, vietor, svetlomety, špina), `quality.json` (úrovne grafiky), `surfaces.json` (trenie povrchov, mäkká zem, pevnosť stromov). Každý parameter má `label` a `source` alebo `estimate`.
- `tests/Kontraband.Physics.Tests/`: xUnit testy, pomocník `TestCar.cs`.
- Súradnice ako v Godote: Y hore, −Z dopredu, +X vpravo. Otočenie (heading) aj riadenie sú kladné doprava. V jadre sú `double`.
- Fyzika auta beží 10 × 1 ms v každom kroku sveta (100 Hz), potom raz `Vehicle.DeformGround`, ktorý zem zmení. Kolesá aj spodok na mäkkej zemi čítajú zem z jadra, Jolt rieši iba nárazy karosérie do pevných vecí (jeho zem je pod mäkkou zemou o 0,6 m nižšie). Tráva a hlina sú mäkké, ostatné povrchy pevné. Jadro vedie, teleso v Jolte ho nasleduje; ak sa jeho rýchlosť alebo poloha zmení inak, je to náraz a jadro zmenu prevezme.
- `CarBody.PlaceAt` a `Teleport` volať iba z `_PhysicsProcess`, inak auto dostane falošný náraz.

## Rozhodnutia

| Dátum | Rozhodnutie |
|---|---|
| 2026-12-27 | Režisér schvaľuje plán etapy 1, potom sa ide bez zastavenia po MVP. Testy za volantom (10 až 12) robí režisér. |
| 2026-12-27 | Repozitár je verejný na GitHube. |
| 2026-12-27 | ABS je prepínateľné v dátovom súbore, predvolene vypnuté. |
| 2026-12-27 | Ťažké iterácie píše Sonnet, ostatné Haiku. |
| 2026-12-27 | Pohotovostná hmotnosť 980 kg (plus vodič 75 kg), svetlá výška 155 mm. |
| 2026-12-27 | Plán etapy 1 schválený. Gravitácia na svahu (ťahanie dole, prevrátenie na priečnom svahu) má vlastné testy. |
| 2026-12-27 | Po skúške etapy 2: zvuk motora tichší a s tlmičom, zadná pružina o 5 % tuhšia (15 300 N/m). Medziplyn pri radení a hmotnosť auta zatiaľ nechať (`NAPADY.md`). |
| 2026-12-27 | Vyslobodenie z blata: opatrne uviaznuté auto dostane von nižší tlak, auto sediace na spodku iba navijak. Prvá jama na lesnej ceste je naladená na tlak, jama na stanici 10 na navijak. |
| 2026-12-28 | Režisér poveril Claude, aby po etape 5a pokračoval samostatne podľa `PLAN.md` (počasie, kabína, častice, voda, úpravy auta, kvalita grafiky, misia). Veci na skúšku za volantom sa zapisujú do `TESTOVANIE.md`. |
| 2026-12-28 | Mokrade v lese sú malé (polomer 7 až 8 m) a iba na miestach, z ktorých sa auto v skúšobných jazdách väčšinou vyslobodí. Postup je najprv nižší tlak, potom navijak; jeho dosah ostáva 5 m. |
| 2026-12-28 | Model auta nie je v repozitári (`game/assets/car/` je v `.gitignore`), bez neho má hra pôvodné jednoduché auto. |

## Stav etáp

1. Fyzikálne jadro: hotové (2026-12-27)
2. Auto v Godote: hotové (2026-12-27), režisér ho vyskúšal
3. Mäkký terén: hotové (2026-12-27); podvozok a jazda mimo trate (časť 3 v `PLAN.md`) hotové 2026-12-28; čaká na skúšku režiséra za volantom (test 10)
4. Počasie: –
5. Prostredie: vzhľad lesa (časť 5a) a voľba kvality grafiky s vetrom (časť 2 v `PLAN.md`) hotové 2026-12-28, čakajú na skúšku režiséra; mapa 1 × 1 km a potok sú v `PLAN.md`
6. Prvá misia: –

### Namerané výsledky časti 3 (podvozok a jazda mimo trate)

| Skúška | Požiadavka | Výsledok |
|---|---|---|
| Hrboľ 10 cm / 1 m pri 50 / 30 km/h | najviac 3,2 / 2,5 g | 2,76 / 2,14 g (predtým 4,9 / 3,7) |
| Predklon pri brzdení zo 60 km/h | 2,2 až 2,8° | 2,40° (predtým 3,58°) |
| Kmeň 15 cm pri 5 km/h, asfalt / hlina | zdvih náboja aspoň 9 cm | 9,2 / 10,4 cm |
| Kmeň 35 cm, plný plyn 5 s z miesta | posun do 0,5 m | 0,21 / 0,25 m |
| Šmyk bokom do pňa bez trenia | energia rastie najviac o 2 % | 0,59 % |
| Vrch vecí v jadre a v Jolte | rozdiel do 20 mm | 5,3 mm (všetkých 33 kameňov, 10 pňov a kmeňov) |
| Les s vlhkosťou nad 0,70 / pod 0,45 | aspoň 1,2 % / 50 % | 1,4 % / 92,5 % |
| Vyslobodenie z 9 mokradí (0,8 bar a navijak), smery po 15° | najviac 4 ťahy | 58 zo 62 jázd |
| Fyzika na krok sveta, bez okna / v okne | 1 ms | 0,27 / 0,62 ms, v blate 0,31 / 0,74 ms |
| Snímky za sekundu za jazdy, stredná, stanica 8, karta do 70 °C | najviac o 3 % menej než predtým | najmenej 63 (predtým 64) |
| To isté hneď po 9 minútach plného výkonu, karta 84 °C, stanica 8 / 9 / 10 | 60 | 53 / 65 / 66 |
| Automatická skúška hry | všetky | 153 zo 153 |

### Namerané výsledky časti 2 (kvalita grafiky)

Najnižšia hodnota za sekundu za jazdy, notebook v zásuvke, RTX 3050, 1920 × 1080.

| Skúška | Požiadavka | Výsledok |
|---|---|---|
| Nízka kvalita, stanica 8 | 75 | 112 |
| Stredná kvalita, stanica 8 | 60 | 64 pri 75 °C, 59 pri 84 °C |
| Stredná kvalita, stanica 8 so svetlami | – | 58 |
| Stredná kvalita, stanica 9 / 10 | 60 | 72 / 69 |
| Vysoká / ultra, stanica 8 | iba zmerať | 54 / 30 |
| Automatická skúška hry | všetky | 129 zo 129 |
| Prvé prepnutie na novú úroveň (F3) | – | obraz sa raz zasekne na 0,3 až 0,4 s, najhoršie 2,5 s; ďalšie prepnutia do 0,11 s |

### Namerané výsledky etapy 5a

| Skúška | Požiadavka | Výsledok |
|---|---|---|
| Snímky za sekundu, stanica 8 / 9 / 10 v stoji | 60 | najmenej 78 / 113 / 71 (notebook, RTX 3050, 1920 × 1080) |
| Snímky za sekundu za jazdy | 60 | najmenej 64 / 73 / 71 |
| Snímky za sekundu za jazdy so svetlami | 60 | najmenej 57 / 66 / 65 |
| Automatická skúška hry | všetky | 120 zo 120, fyzika 0,24 ms na krok sveta |
| Tráva po skoku na inú stanicu | 1 s | najviac 0,65 s |
| Čistá kópia bez modelu auta | hra sa spustí | import, zostavenie a skúška za 58 s |

### Namerané výsledky etapy 3

| Skúška | Požiadavka | Výsledok |
|---|---|---|
| 6. Tlak a zaborenie v blate, jazda | nižší tlak = menšie zaborenie | 3,70 / 3,38 / 2,52 cm pri 2,2 / 1,5 / 0,8 bar |
| 7. Opakovaný prejazd | koľaj sa prehlbuje, prírastky klesajú | 3,7 → 5,0 → 6,1 → 6,6 → 7,1 → 7,3 cm |
| 8. Koľaj hlbšia než svetlá výška | auto sadne na spodok | 25 cm: stojí, spodok nesie 5,7 kN; 8 cm: prejde |
| 10. Zahrabanie plným plynom (hra, stanica 10) | auto uviazne | 0 km/h, predné koleso 22 cm hlboko |
| 10. Vyslobodenie navijakom (stanica 10) | auto sa dostane z jamy | jeden strom, 36 s |
| 10. Vyslobodenie tlakom (prvá jama na lesnej ceste) | pomôže nižší tlak | spiatočka 0,29 m pri 2,2 bar, 31 m pri 0,8 bar |
| Prejazd z blata na asfalt | bez skoku síl | najviac 14 % za 1 ms |
| Čas fyziky na krok sveta v blate | 1 ms | 0,30 ms (notebook) |
| Snímky za sekundu v lese (notebook, RTX 3050) | 60 | 258 až 287 za jazdy, bez vsync |

### Namerané výsledky etapy 2 (automatická skúška v Godote)

| Skúška | Limit | Výsledok |
|---|---|---|
| Poloha auta v Jolte a v jadre pri jazde | 1 mm | 0,008 mm |
| 0–100 km/h s klávesnicou (postupný nábeh plynu) | 10 až 13 s | 11,79 s |
| Náraz do múru 43 km/h | auto stojí, neprejde | stojí |
| Státie na svahu 20 % / priečnom 30 % po ustálení, 5 s | 2 mm | 0,04 mm / 0,32 mm |
| Zráz 45° | auto sa prevráti | prevrátilo sa |
| Čas fyziky na krok sveta (10 ms) | 1 ms | 0,2 až 0,45 ms (notebook, RTX 3050) |

60 FPS na cieľovom počítači (i5-10400F, RX 6600) treba overiť tam.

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
