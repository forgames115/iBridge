# iBridge Studio · Windows 10

Stiahni [iBridgeStudio.exe](https://github.com/forgames115/iBridge/raw/refs/heads/studio-12pro/Studio/iBridgeStudio.exe). Pôvodný iBridge Plus zostáva [v samostatnej vetve](https://github.com/forgames115/iBridge/tree/stable/ibridge-plus-9354396/WindowsUSB). Zmeny a ďalšie testy sú v [pláne vývoja](ROADMAP.md).

SHA-256 pre nepodpísanú Windows zostavu je b76eb848b5244f8587927563dc8670e11ebf25a07a437e1d45e43489681863b0.

## Rýchly štart

1. Pripoj odomknuté telefóny cez USB. Na každom povoľ dôveru k počítaču a zapni TrollVNC s portom 5901. Pre USB použi Bind Address 127.0.0.1 a nastav heslo. Ak predchádzajúci viewer už nepotrebuješ, zatvor ho, aby neodoberal ďalší obraz.
2. V programe vyber podľa modelu iPhone 12 Pro a Otvoriť okná. Model sa doplní po načítaní údajov zo zariadenia. Po odpojení použi Obnoviť. Číslo USB sa môže zmeniť.
3. Klikni na Médiá a plánovač. Pre plánovač musí byť skupinové ovládanie vypnuté. Na skúšku zadaj „Prečítať displej OCR“, vyber Rozobrať príkaz a Spustiť teraz. Skontroluj výsledok v spodnom zázname.
4. Príklad „O 16:30 otvor Doritos pre @kolo2, Instagram a posuň 3 reels.“ iba vyplní návrh po kliknutí na Rozobrať príkaz. Skontroluj profil a čas. Uložiť a pripnúť nevytvára aktívny časovač. Zvoľ Naplánovať alebo Spustiť výber. Na druhú úlohu klikni Nová úloha, aby sa neprepísala vybratá. Pomocou Ctrl vyber viac úloh a spusti ich zhora nadol.
5. Denná úloha používa lokálny čas Windows. Čas je začiatok postupu, zverejnenie je ručné. PC musí byť zapnutý, program spustený, telefón odomknutý a jeho obraz pripojený. Zmeškanie viac než dve minúty nevyvolá oneskorené spustenie po návrate. STOP zastaví frontu, Vypnúť čas zruší ďalšie termíny.

## Médiá a text

- Skopíruj súbor v Prieskumníkovi a stlač Ctrl+V v editore alebo pretiahni súbory na okno. Snímka zo schránky sa uloží ako PNG. Bežné súbory sú v zozname odkazov na PC. Výber v zozname určuje jeden súbor úlohy. Pri presune alebo úprave média úlohu znova ulož.
- Cez 12 Pro → Filza sa médium uloží do /var/mobile/Media/Downloads/iBridge. Cez 12 Pro → Fotky musí byť v popredí otvorená iBridge Photos a musí mať povolené pridávanie. [Zostavenie prijímača](https://github.com/forgames115/iBridge/actions/runs/49412318109) používa lokálny port 49171. Aplikáciu po importe zavri. Pri problémoch over vo Fotkách, či už súbor nebol pridaný.
- Ctrl+V v okne telefónu odošle text cez VNC a klávesy Command+V. Ctrl+Shift+V iba prenesie text. Vyžaduje podporu schránky v TrollVNC a povolenie iOS, podľa potreby v telefóne zvoľ Vložiť. Nikdy nevkladaj heslo do skupiny.
- Pri príprave Reelu skontroluj používateľské meno a súbor v okne. Výber v galérii a posledné potvrdenie v Instagrame robíš ručne. Počas otázok možno ovládať telefón ručne. Pri bežiacom kroku dotyk v okne 12 Pro preruší postup.
- Plány, texty a cesty k súborom sa ukladajú v používateľskom profile Windows v priečinku %LOCALAPPDATA%\iBridgeStudio bez šifrovania. Odstránenie položky zo zoznamu nevymaže súbor. Projekt neukladá heslo VNC ani neposiela používateľské súbory na GitHub.

## Lokálny model a nástroje

Jednoduché príkazy spracúva pevný parser bez API. Voľba Lokálna AI zavolá lokálnu [Ollama](https://ollama.com/download/windows) na 127.0.0.1:11434 s modelom [qwen2.5:0.5b](https://ollama.com/library/qwen2.5:0.5b). Po inštalácii Ollama sa model stiahne príkazom `ollama pull qwen2.5:0.5b`. Model dostane text príkazu, obraz spracúva lokálne OCR Windows. Model navrhne plán, nevykonáva vlastné skripty. Vždy skontroluj návrh.

Požiadavky sú Windows 10 s .NET Framework 4.8, jazyk OCR Windows, Apple Mobile Device Service, Python 3.12 v lokálnom profile s pymobiledevice3 a TrollVNC. Program sa zostaví cez build.ps1. Testy sú `python test_studio.py`, `iBridgeStudio.exe --selftest`, `--identify`, `--bench` a `--readcheck`. Posledné tri vyžadujú pripojené zariadenia. Testy cez EXE v PowerShelli spusti s potrubím do Out-String.

Inšpirácia: [Nomix Planner](https://nomixclicker.com/manuals/tpost/x441tls5e1-automation-with-ai-planner), [SideTap](https://github.com/ucsandman/sidetap), [Pinky](https://github.com/DIYgod/pinky).