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
- .NET SDK 11.0.101, nainštalovaný iba runtime 11. Knižnica pre Godot cieli na `net8.0`, testy na `net11.0`.
- git 2.34.1, gh prihlásené.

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

1. Fyzikálne jadro: rozpracované
2. Auto v Godote: –
3. Mäkký terén: –
4. Počasie: –
5. Prostredie: –
6. Prvá misia: –
