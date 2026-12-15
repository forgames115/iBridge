# iBridge Studio · plán vývoja

## Studio 2

- Na 12 Pro prešli opakované otvorenia prijímača a prenosy JPG a MP4. Na iPhonoch 8 a 8 Plus treba otestovať ich rozloženie a podpis IPA.
- Na testovacom obrázku Moondream odpovedal približne za 74 sekúnd. Model je voliteľný. Na rýchle kroky používaj OCR.
- Qwen v skúške vynechal parametre. Lokálny parser preto uprednostňuje priamo zadaný čas, profil, počet posunov a kontajner.

## Čo je pripravené

| Etapa | Výsledok | Overenie |
| --- | --- | --- |
| 0 · Stabilná verzia | [iBridge Plus](https://github.com/forgames115/iBridge/tree/stable/ibridge-plus-9354396/WindowsUSB) zostáva samostatne. Studio má vlastný EXE a údaje. | Vetva vychádza z revízie 9354396. |
| 1 · Pripojenie | Klient uvádza model, iOS, aktuálny USB identifikátor a rozmery prenosu. Automatizácia používa odtlačok prvého jednoznačne rozpoznaného 12 Pro. | Fyzický 8 Plus a 12 Pro, simulovaný iPhone 8. |
| 2 · Odozva | Zlib, RGB565, čiastočné aktualizácie a výmena čakajúcej snímky novšou. | Súbežný príjem najmenej štyroch celých snímok na každý z dvoch telefónov za približne sekundu. To nevyjadruje oneskorenie dotyku. |
| 3 · Médiá | Súbory, schránka, náhľad, prenos do Filzy, samostatný prijímač pre Fotky. | USB prenos do priečinka overený v Plus. Na 12 Pro potvrdil PhotoKit cez funkciu Upload v Studio uloženie JPG a dvojsekundového MP4. |
| 4 · Plánovač | Okamžitá úloha, uloženie predlohy, fronta, denné opakovanie, STOP. | Príkaz na čítanie obrazovky vykonaný v editore na 12 Pro. Príklad kolo2 uložený bez aktivácie. |
| 5 · Asistované kroky | Lokálne OCR, vyhľadávanie názvov, navigácia a potvrdenia. Voliteľný preklad príkazu cez Ollama. | OCR overené. Výber profilu, vkladanie do Instagramu a lokálny model vyžadujú samostatné skúšky. |

## Ďalší postup

1. **Fotky na 12 Pro.** Prijímač je nainštalovaný a oba skúšobné prenosy dostali potvrdenie, keď aplikácia zostala v popredí. Samostatne overiť Ctrl+V z Prieskumníka, prehratie videa a odpojenie kábla počas prenosu. Pri chýbajúcom potvrdení pred opakovaním skontrolovať Fotky, aby nevznikla kópia.
2. **Ovládanie obrazovky.** Vyskúšať aplikácie v používanom jazyku. Skontrolovať odlišné varianty Doritos Legacy a otvorenie rovnakého mena v Instagrame. Nejednoznačné, chýbajúce alebo podobné mená musia zastaviť automatický výber. Otestovať diakritiku aj emoji v rozpísanom texte.
3. **Lokálny model.** Na súbore slovenských príkazov porovnať presnosť pevného parsera a lokálneho modelu. Osobitne kontrolovať profil, súbor, popis a čas. Ak model doplní neexistujúce údaje, návrh zamietnuť. Neodosielať obrazovku ani heslá na externý server.
4. **Príprava videa.** Priradiť potvrdený import konkrétnemu súboru a ukázať miniatúru spolu s dĺžkou. Overiť zhodu pred vložením popisu. Dnes sa výber v aplikácii a zverejnenie vykonávajú ručne. Na publikovanie v presnom čase preveriť plánovanie cez podporované rozhranie Instagramu pre daný typ účtu.
5. **Viac telefónov.** Zmerať čas od stlačenia po prvú zmenu obrazu, medián a 95. percentil. Skontrolovať 8, 8 Plus a 12 Pro na rovnakom obsahu. Zvlášť kalibrovať hornú a dolnú lištu, kde rovnaké percentá obrazovky nemusia znamenať rovnaké tlačidlo. Automatizáciu ponechať iba na 12 Pro.

## Návrat k Plus

Zastav úlohy, vypni aktívne časy a ukonči Studio. Spusti iBridgePlus.exe. Plány zostanú lokálne a v Plus sa nespustia. Pri porovnávaní odozvy nechaj na každom telefóne len jeden aktívny prehliadač VNC.