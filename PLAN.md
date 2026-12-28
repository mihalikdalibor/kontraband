# Plán ďalšieho vývoja

Zadanie režiséra z 2026-12-28. Robí sa po častiach v tomto poradí. Každá časť má vlastný plán, testy, meranie FPS, nezávislú kontrolu kódu, zápis v dokumentoch a commit. Čo treba vyskúšať za volantom, je v [TESTOVANIE.md](TESTOVANIE.md).

Pri spore platí poradie zo zadania: čitateľný boj s terénom, uveriteľná fyzika, 60 FPS, grafika.

| # | Časť | Čo v nej bude | Stav |
|---|---|---|---|
| 1 | Etapa 5a: vzhľad lesa | svetlo, hmla, materiály zeme, tráva, stromy, auto, špina, svetlomety, lístie | hotová |
| 2 | Kvalita grafiky a efekty | voľba grafiky (nízka až ultra), hustejšia príroda, efekty podľa tabuľky nižšie | hotová |
| 3 | Podvozok a jazda mimo trate | kontrola pruženia, tlmičov, stabilizátora a prenosu váhy; mokrade v lese, kde auto uviazne aj mimo cesty; kolesá prechádzajú cez kmene, pne a kamene | hotová |
| 4 | Počasie (etapa 4) | dážď, sneženie, mráz a ľad, vietor; mokrá a zasnežená zem, priľnavosť, teplota, reakcia auta | – |
| 5 | Kabína | pohľad vodiča, otáčajúci sa volant, prístroje, stierače, dážď a špina na skle | – |
| 6 | Častice podľa fyziky | hmotnosť, odpor vzduchu, dopad; narážajú do auta a zeme, množstvo podľa odobratej zeme | – |
| 7 | Voda | potok a jazierko s prúdením, odleskami a priehľadnosťou; brod, vztlak, utopenie motora a auta | – |
| 8 | Mapa 1 × 1 km | väčší les so strmou lúkou, rozbitou cestou a potokom | – |
| 9 | Úpravy auta | pneumatiky a disky, zdvih, pohon všetkých kolies, silnejší motor, prevodovka, spojka | – |
| 10 | Prvá misia (etapa 6) | papierová mapa, kompas, náklad, checkpointy | – |

## Grafické efekty: čo sa oplatí

Zmerané 2026-12-28 na lesnej ceste (stanica 8, 1920 × 1080, RTX 3050 v notebooku, snímka asi 13 ms). Cena je čas navyše na jednu snímku.

| Efekt | Prínos v našom lese | Cena | Rozhodnutie |
|---|---|---|---|
| Color grading | najväčší: referencia má jas od 0,12 do 0,72, hra iba od 0,22 do 0,45 | takmer 0 | **áno**, vždy |
| Objemové svetlo (hmla) | lúče svetlometov a hĺbka medzi stromami | 0,9 ms | **áno**, od strednej kvality |
| HDRI obloha | už je; pre každé počasie bude vlastná | 0 | **áno**, vždy |
| Roughness | už je v materiáloch; mokrá zem, blato a kôra sa lesknú rôzne | 0 | **áno**, vždy |
| Ambient occlusion | malý, tmavšie miesta pod trávou a autom | 2,6 ms, vysoká kvalita 4,3 ms | **áno**, od strednej kvality, na nízkej vypnuté |
| Žiara svetiel (glow) | viditeľná iba so zapnutými svetlami | 0,6 ms | **áno**, od vysokej kvality |
| Mäkké tiene | lacná verzia už je; presný polotieň na obraze nevidno | presný 10 ms | lacná **áno**, presná **nie** |
| Subsurface scattering | na lístí nevidno rozdiel; presvitanie listov už rieši lacnejší výpočet | 0,4 ms | **nie** |
| Odrazené svetlo (SSIL) | takmer neviditeľný | 2,6 ms | iba na ultra |
| Motion blur | pri 5 až 40 km/h malý a zhoršuje čitateľnosť terénu, Godot ho nemá | nemerané | **nie** pre celý obraz, iba rozmazanie rýchlo sa točiacich kolies |
| Zmenšené rozlíšenie s dopočítaním (FSR 2) | rovnaký dojem, jemnejšie detaily sú mäkšie | ušetrí 3,3 ms | **áno**, na nízkej kvalite |

## Doslovné požiadavky režiséra

Aby sa pri delení na časti nič nestratilo:

- rôzne vonkajšie podmienky, počasie a reakcia auta naň
- stierače, pohľad z prvej osoby, volant
- úpravy auta: kolesá, AWD, lepší motor, prevodovka, spojka
- fyzikálne správne častice: ich hmotnosť, odlietanie, efekty; reálne narážajú do auta a nelietajú cezeň
- správne správanie podvozku
- živá grafika, hustá príroda aj pri nižších FPS, možnosť zvoliť grafiku
- dynamický les, voda, povrch, viditeľnosť
- fyzikálne pravidlá aj mimo trate: auto sa dá zahrabať všade
- realistický pohyb vody s odleskami a priehľadnosťou, auto sa dá utopiť
- postupne zapisovať, čo má režisér otestovať
