# Offroad simulátor zo slovenských lesov: zadanie

Označenie: **[NÁVRH]** = doplnil Claude, režisér môže zmeniť. **[ODHAD]** = číslo bez zdroja, treba overiť.

## 1. Cieľ

Offroad simulátor z pohraničia s Ukrajinou. Hráč pašuje cigarety a alkohol cez les v zlom počasí. Claude vyvíja, ja režírujem a testujem. Hra je najprv pre mňa.

- **Jadro:** boj s terénom. Dostať sa obyčajným autom tam, kam nepatrí.
- **Druhá vrstva:** voľba trasy podľa mapy a kompasu, s približným cieľom.
- **Podpora, nie jadro:** úpravy auta (FWD na AWD, RWD na AWD, pneumatiky, výška, navijak).
- **Rok:** 2005

**Keď sa ciele dostanú do sporu, platí poradie:** 1. čitateľný boj s terénom, 2. uveriteľná fyzika, 3. 60 FPS, 4. grafika.

## 2. Čo si budem všímať

1. Fyzika auta a jeho správanie v rôznych podmienkach
2. Počasie: dĺžka a intenzita dažďa a sneženia, pribúdanie snehu na zemi aj na aute
3. Reakcia prostredia na moju jazdu: koľaje, jama pri hrabaní na mieste
4. Vplyv výšky auta, pneumatík a vonkajšej teploty
5. Mráz: zamrznutá zem je pevnejšia ako rozmočená, ľad na mlákach praská podľa hrúbky

**Nebude sa mi páčiť:** auto pôsobí arkádovo, auto je zbytočne neprirodzene ťažké, materiál nereaguje.

## 3. Desať minút hrania [NÁVRH]

Večer, dážď, červený malý sedan s plným kufrom. Na papierovej mape je krúžok približne tam, kde ma čakajú. Asfalt končí, začína lesná cesta. Po kilometri je rozbitá od ťažby. Buď ju prejdem, alebo skúsim lúku nad ňou, ktorá je strmšia a mokrá. Vyberiem lúku. V polovici predné kolesá začnú hrabať a auto si sadá. Každý ďalší plyn ma zakope hlbšie. Zastavím, upustím kolesá, zaháknem navijak o strom a po metroch sa vytiahnem. Hore som o štvrť hodinu neskôr a viem, že späť pôjdem inou cestou.

## 4. Pocit z auta

| Zdroj | Čo z neho berieme | Čo neberieme |
|---|---|---|
| BeamNG | Pohonné ústrojenstvo, pneumatiky, vplyv tlaku, prenos váhy | Deformovateľnú karosériu |
| Spintires | Terén, blato, koľaje, tempo, navijak | Pocit z ťažkého nákladiaka |
| GTA IV / VI | Kameru, viditeľné náklony, čitateľnosť na klávesnici | Zjednodušenú priľnavosť |

- Auto váži okolo tony a má tak aj pôsobiť: ochotne reaguje, ale má zotrvačnosť a viditeľné náklony.
- Prevrátenie: hlavne keď sa kolesá bokom zaryjú do mäkkej zeme, narazia na prekážku, alebo na priečnom svahu.
- Hrabanie na mieste vyhadzuje materiál, prehlbuje jamu a posadí auto na podvozok.

## 5. MVP

**Bude**
- Jedno auto: červený malý sedan podľa Renault Thalia 1.4 16V
- Klávesnica, manuálna prevodovka s automatickou spojkou, ručná brzda, nádrž, svetlá, nastaviteľný tlak v pneumatikách
- Prostredie: kus lesa asi 1 × 1 km [NÁVRH] so strmou lúkou, rozbitou cestou, mlákami a potokom
- Povrchy: tvrdý, tráva, blato, sneh
- Počasie zvolené pred misiou (sucho, dážď, sneženie) s nastaviteľnou intenzitou. Počas jazdy mokne zem a pribúda sneh na zemi aj na aute.
- Navijak: kliknutím na strom do 5 m od auta sa auto priťahuje. Dosah je nastaviteľná hodnota.
- Checkpointy. Keď zapadnem definitívne, pokračujem od posledného.
- Prvá misia: prevezti náklad z bodu A do bodu B podľa mapy a kompasu
- Zvuk motora a kolies podľa otáčok a záťaže [NÁVRH]
- Ladiaci panel: otáčky, prevod, sily, zaborenie a preklz každého kolesa [NÁVRH]

**Hneď po MVP (V1.1):** mráz a ľad, lopata, prehriatie a utopenie motora, defekt

**Neskôr:** garáž a AWD prestavby, ďalšie autá, väčší svet, dialógy, postavy, vystúpenie z auta, gamepad, multiplayer

## 6. Fyzika

**Frekvencia:** kolesá, pneumatiky a pohon 1000 Hz. Svet a kolízie 60 až 120 Hz. Terén sa mení raz za krok sveta.

**Modely**
- Tvrdý povrch: trecí model pneumatiky s kombinovaným sklzom (Pacejka alebo brush), samostatné riešenie blízko nulovej rýchlosti
- Mäkký povrch: Bekker-Wong pre zaborenie, Janosi-Hanamoto pre šmykovú silu
- Tlak v pneumatike mení kontaktnú plochu, a tým zaborenie, tuhosť a valivý odpor
- Motor: krivka krútiaceho momentu, zotrvačnosť, brzdenie motorom, zhasnutie
- Pohon: spojka, prevodovka, otvorený diferenciál. Pripravené na AWD a uzávierky.

**Terén je jedna mriežka.** Každá bunka má: výšku, materiál, vlhkosť, zhutnenie, hĺbku snehu, teplotu, hĺbku vody a hrúbku ľadu. Všetko, čo si budem všímať, mení tieto hodnoty:

| Udalosť | Čo sa zmení |
|---|---|
| Dážď | Rastie vlhkosť podľa intenzity a času, plnia sa priehlbiny |
| Sneženie | Rastie hĺbka snehu na zemi, samostatná vrstva na aute |
| Prejazd kolesa | Klesá výška, rastie zhutnenie, po stranách vzniká val |
| Preklz na mieste | Materiál sa odoberie spod kolesa a odletí |
| Mráz | Vlhká zem tvrdne, na vode rastie ľad |

- Hĺbka kopania a výška nánosu majú limit. Ukladajú sa iba zmenené časti mapy.
- Stromy a kamene sú pevné objekty s trením. Strom má pevnosť pre navijak.

**Ľad (V1.1)**
- Hrúbka rastie s dĺžkou a silou mrazu, približne s odmocninou z nazbieraných mrazových stupňov (Stefanov vzorec, koeficient [ODHAD])
- Hrúbka ≥ hĺbka mláky: zamrzla celá, správa sa ako pevný povrch
- Inak je pod ľadom voda. Únosnosť podľa Goldovho vzorca P = A · h². Pri prekročení ľad praskne a koleso prepadne.
- Goldov vzorec je určený na veľké ľadové plochy a bezpečné zaťaženie. Pre mláku je to len východisko, hodnota A sa doladí.
- Zdroj: https://dnr.state.mn.us/safety/ice/ice-thickness-guidelines-weight.html

## 7. Referenčné auto

Renault Thalia 1.4 16V, 72 kW (98 k), predný náhon, manuál, červená, 2005:

| Údaj | Hodnota |
|---|---|
| Pohotovostná hmotnosť | 980 kg |
| Celková hmotnosť | 1475 kg |
| Výkon | 72 kW pri 6000 ot./min |
| Krútiaci moment | 127 Nm pri 3750 ot./min |
| Prevodovka | 5 stupňov, manuálna |
| 0–100 km/h | 11,2 s |
| Maximálna rýchlosť | 186 km/h |
| Rozmery (d × š × v) | 4171 × 1639 × 1437 mm |
| Rázvor | 2472 mm |
| Rozchod vpredu / vzadu | 1406 / 1386 mm |
| Pneumatiky | 175/65 R14 |
| Svetlá výška | 155 alebo 175 mm, zdroje sa líšia |

Zdroje: https://autoboom.co.il/en/catalog/cars/renault/thalia/1-generation-restyling-2/sedan/44405 (verzia vyrábaná 2006–2008) a https://autoboom.co.il/en/catalog/cars/renault/thalia/1-generation/sedan/44419 (prvá verzia, svetlá výška 155 mm). Overiť pre ročník 2005.

Dohľadať: prevodové pomery (prevodovka radu JB alebo JH), výška ťažiska, tuhosť pruženia, rozloženie hmotnosti.

Auto v hre je napodobenina bez loga a názvu. Reálne sú parametre.

## 8. Hotové, keď

**MVP je hotové, keď funguje auto, fyzika, prostredie a prvá misia.** Overíme to takto [NÁVRH]:

**Automatické testy**
1. 0–100 km/h: 11,2 s ± 10 %
2. Maximálna rýchlosť: 186 km/h ± 5 %
3. Brzdenie zo 100 km/h na suchom asfalte: 40 až 45 m [ODHAD]
4. Auto na ručnej brzde na 20 % svahu sa za minútu nepohne o viac ako 1 cm
5. Na rovnom suchom asfalte sa auto pri prudkom zatočení šmýka, neprevráti
6. Nižší tlak v pneumatikách = menšie zaborenie v blate
7. Opakovaný prejazd tou istou stopou koľaj prehlbuje
8. Keď je koľaj hlbšia než svetlá výška, auto sadne na podvozok
9. Dlhší alebo silnejší dážď = mäkšia zem. Dlhšie sneženie = hlbší sneh.

**Moje testy za volantom**
10. Auto viem utopiť v blate zlým jazdením a vyslobodiť navijakom alebo znížením tlaku
11. Nepôsobí arkádovo ani neprirodzene ťažko
12. Prejdem prvú misiu a chcem ju skúsiť znova

**Výkon**
13. 60 FPS pri 1080p na i5-10400F, RX 6600 8 GB, 32 GB RAM. Fyzika najviac 4 ms na snímku.

## 9. Štýl

**Rozhodnuté: realistický.** Hlavná referencia je `referencie/styl-3-realisticky.png`: zamračené mäkké svetlo, hmla medzi stromami, tlmené farby, zašpinené auto, mokré rozbité blato. Doplnková referencia je hra Dune Field (odozva povrchu, prach).

- Etapy 1 až 4: jednoduché zástupné auto a terén. Vzhľad nesmie brzdiť fyziku.
- Etapa 5: PBR materiály, mäkké tiene, hmla, husté lístie a tráva, častice blata a snehu, mokrý povrch, špina pribúdajúca na aute
- Neskôr: objemové svetlo, dážď na skle
- Vynechať: screen space reflections
- Les: bučina so smrekmi. Terén neskôr z reálnych výškových dát ÚGKK (mriežka 1 m).
- **Modely:** auto, stromy a textúry budú hotové modely s licenciou, ktorá dovoľuje použitie v hre. Claude navrhne možnosti, režisér vyberie. Zdroj a licenciu každého modelu zapisovať do LICENCIE.md.
- Referenčný obrázok je statický render. V hre má prednosť 60 FPS pred zhodou s obrázkom.

## 10. Technológia

- **Engine:** aktuálny stabilný Godot 4, verzia .NET, vstavaná fyzika Jolt pre kolízie
- **Jazyk:** C#
- **Fyzikálne jadro:** samostatná C# knižnica bez závislosti od Godotu, testovateľná bez grafiky
- **Kolesá:** vlastný model, nie vstavaný VehicleBody3D
- **Terén:** začať vlastnou malou mriežkou, pre celú mapu overiť Terrain3D
- **Ovládanie:** klávesnica s postupným nábehom plynu, brzdy a volantu. Vstup oddeliť tak, aby sa gamepad dal doplniť.

## 11. Etapy

Každá končí hrateľnou verziou, prejdenými testami a commitom. Ďalšia začne až po mojom schválení.

1. **Fyzikálne jadro:** motor, pohon, pneumatiky, pruženie. Testy 1 až 5 bez grafiky.
2. **Auto v Godote:** pevná zem, kamera, klávesnica, zvuk, ladiaci panel.
3. **Mäkký terén:** blato, koľaje, zahrabanie, navijak, tlak. Testy 6 až 8 a 10.
4. **Počasie:** dážď, vlhkosť, pribúdanie snehu na zemi a na aute. Test 9.
5. **Prostredie:** les, svetlo, hmla, častice, realistický vzhľad podľa referencie.
6. **Prvá misia:** mapa, kompas, náklad, checkpointy. Testy 11 až 13.

## 12. Najväčšie riziká

1. Kmitanie a kĺzanie auta takmer na nule, čiže presne tam, kde sa hra odohráva
2. Prepojenie jadra na 1000 Hz s pomalším svetom Jolt
3. Terén: jemná mriežka na koľaje a zároveň výkon
4. Ovládanie presnej fyziky klávesnicou
5. Realistický štýl: potrebuje kvalitné modely auta a stromov a hustá vegetácia zaťaží grafickú kartu

## 13. Kto čo robí

**Režisér:** inštalácia nástrojov, schválenie plánu každej etapy, testovacie jazdy, výber modelov auta a stromov, výber zvukov, výber miesta na mape.
**Claude:** kód, testy, dohľadanie údajov, ladenie podľa spätnej väzby, dokumentácia.

Každý parameter pocitu (tuhosť, tlmenie, trenie, citlivosť volantu, mäkkosť blata) musí byť v dátovom súbore a meniteľný za jazdy v ladiacom paneli.

## 14. Postup pre Claude Code

Ešte neprogramuj. Prečítaj toto zadanie, polož mi otázky k nejasnostiam, over údaje označené ako [ODHAD] a „dohľadať", napíš plán **iba pre etapu 1** a počkaj na schválenie. Rozhodnutia zapisuj do CLAUDE.md. Nové nápady mimo aktuálnej etapy zapisuj do NAPADY.md, neimplementuj ich.
