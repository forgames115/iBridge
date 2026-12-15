# iBridge Studio 2 · Windows 10

Stiahni [iBridgePhotos.ipa](https://github.com/forgames115/iBridge/raw/refs/heads/studio-12pro/Studio/iBridgePhotos.ipa) a [iBridgeStudio.exe](https://github.com/forgames115/iBridge/raw/refs/heads/studio-12pro/Studio/iBridgeStudio.exe). Na PC môže byť nová zostava pomenovaná iBridgeStudio2.exe. Pôvodný [iBridge Plus](https://github.com/forgames115/iBridge/tree/stable/ibridge-plus-9354396/WindowsUSB) zostáva samostatne.

## Prenos na jeden alebo viac iPhonov

1. Na každom iPhone musí byť nainštalovaná iBridge Photos. IPA má ad hoc podpis a nie je distribučnou zostavou z App Store. Ponechaj ikonu na prvých troch stránkach plochy mimo priečinka, bez premenovania. Pri prvom otvorení povoľ pridávanie do Fotiek.
2. Pripoj odomknutý telefón káblom a zapni TrollVNC na porte 5901. Použi lokálnu adresu 127.0.0.1. Na PC vyber telefón podľa modelu a zvoľ **Pripojiť vybrané**. Jeden telefón uvidíš uprostred. Pre viac vyber **Samostatné okná**.
1. Klikni na **Do Fotiek cez aplikáciu** a vyber súbory. Studio použije živý obraz a OCR na nájdenie ikony. Počká na pripravenosť a cez USB prenesie súbory. Telefón počas prenosu nechaj odomknutý. Pri nejasnom výsledku skontroluj Fotky pred opakovaním. Ak rozpoznanie zlyhá, otvor prijímač ručne. Po importe ho zavri.
4. V **Médiá a plánovač** je samostatný výber pre 12 Pro. Použi Ctrl+V alebo potiahni súbor a klikni na **12 Pro → Fotky**. Používateľom vložená snímka zo schránky sa uloží ako PNG. Bežné súbory sa odkazujú podľa cesty. Import cez Filzu používa /var/mobile/Media/Downloads/iBridge.

## Kontrola po kroku

Voľba **Obraz po kroku** odošle na lokálnu Ollama jednu JPEG snímku s výškou 768 px po automatickom dotyku, geste, vložení popisu a ručnom potvrdení. Ďalší krok čaká na odpoveď. Snímky sa neukladajú do súborov. Textový opis je v obmedzenom denníku. Model moondream je pozorovateľ. Jeho odpoveď nevykonáva dotyky. Navigácia používa OCR, overené postupy a ručnú kontrolu. Funkciu nezapínaj pri súkromných údajoch. Pri chýbajúcom modeli sa úloha zastaví. Bez tejto voľby funguje OCR samostatne.

Pole Instagram je meno profilu. Pole Kontajner je samostatný názov, napríklad Container 3. V Doritos ručne potvrď Switch. Kontrola používa hornú časť displeja, kde je Current Session. Zverejnenie je ručné. Čas určuje štart úlohy. Pri otvorení starého plánu doplň kontajner, ak sa jeho názov líši od účtu.

## Plánovanie

1. Klikni na Médiá a plánovač. Pre plánovač musí byť skupinové ovládanie vypnuté. Na skúšku zadaj „Prečítať displej OCR“, vyber Rozobrať príkaz a Spustiť teraz. Skontroluj výsledok v spodnom zázname.
2. Príklad „O 16:30 otvor Doritos pre @kolo2, Instagram a posuň 3 reels.“ iba vyplní návrh po kliknutí na Rozobrať príkaz. Skontroluj profil a čas. Uložiť a pripnúť nevytvára aktívny časovač. Zvoľ Naplánovať alebo Spustiť výber. Na druhú úlohu klikni Nová úloha, aby sa neprepísala vybratá. Pomocou Ctrl vyber viac úloh a spusti ich zhora nadol.
3. Denná úloha používa lokálny čas Windows. Čas je začiatok postupu, zverejnenie je ručné. PC musí byť zapnutý, program spustený, telefón odomknutý a jeho obraz pripojený. Zmeškanie viac než dve minúty nevyvolá oneskorené spustenie po návrate. STOP zastaví frontu, Vypnúť čas zruší ďalšie termíny.


## Úložisko a modely

Plány, texty a cesty k súborom sa ukladajú v používateľskom profile Windows v priečinku %LOCALAPPDATA%\iBridgeStudio bez šifrovania. Odstránenie položky zo zoznamu nevymaže súbor. Projekt neukladá heslo VNC ani neposiela používateľské súbory na GitHub.

## Lokálny model a nástroje

Jednoduché príkazy spracúva pevný parser bez API. Voľba Lokálna AI zavolá lokálnu [Ollama](https://ollama.com/download/windows) na 127.0.0.1:11434 s modelom [qwen2.5:0.5b](https://ollama.com/library/qwen2.5:0.5b). Po inštalácii Ollama sa model stiahne príkazom `ollama pull qwen2.5:0.5b`. Model dostane text príkazu, obraz spracúva lokálne OCR Windows a pri zapnutí obrazovej voľby aj lokálny model stiahnutý príkazom `ollama pull moondream`. Model navrhne plán, nevykonáva vlastné skripty. Vždy skontroluj návrh.

Požiadavky sú Windows 10 s .NET Framework 4.8, jazyk OCR Windows, Apple Mobile Device Service, Python 3.12 v lokálnom profile s pymobiledevice3 a TrollVNC. Program sa zostaví cez build.ps1. Testy sú `python test_studio.py`, `iBridgeStudio.exe --selftest`, `--identify`, `--bench` a `--readcheck`. Posledné tri vyžadujú pripojené zariadenia. Testy cez EXE v PowerShelli spusti s potrubím do Out-String.

Inšpirácia: [Nomix Planner](https://nomixclicker.com/manuals/tpost/x441tls5e1-automation-with-ai-planner), [SideTap](https://github.com/ucsandman/sidetap), [Pinky](https://github.com/DIYgod/pinky).