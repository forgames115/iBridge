# iBridge Multi USB

Spusť **iBridgeRun.exe** na Windows 10 s .NET Framework 4.8 a službou Apple Mobile Device Service. Toto je samostatná verzia vedľa pôvodného iBridgeUSB.exe. Obsahuje vlastný klient RFB 3.8, TightVNC Viewer ani Python na bežné používanie nepotrebuješ. EXE je nepodpísané.

SHA-256: 67e934c21b432baeeb002f755cbd0d5942b101e7d1eab594b4b28b7f64723518

## Displeje a gestá
1. Odomkni iPhony, pripoj ich dátovými káblami a na každom potvrď dôveru počítaču. V [TrollVNC JB](https://havoc.app/package/trollvncjb) povoľ ovládanie a nastav port 5901. Pre prístup iba cez USB nastav Bind Address na 127.0.0.1. Použi VNC heslo. Klasické VNC nešifruje obraz.
2. Jeden pripojený telefón sa pri štarte otvorí automaticky. Pri viacerých klikni na Obnoviť, označ USB čísla a klikni na Otvoriť okná. USB čísla sa po odpojení môžu zmeniť. Pri rôznych heslách otváraj zariadenia po jednom. Pole hesla sa po otvorení vymaže.
3. Kliknutie je dotyk, držanie a ťahanie sú gestá, pravé tlačidlo je Domov. Späť vyšle potiahnutie z ľavého okraja v podporovaných aplikáciách. Apky alebo dvojklik kolieskom vyšle dvojité Domov. Kartu v prepínači zavri potiahnutím nahor. Aj tieto ovládacie prvky rešpektujú skupinový režim. Koliesko a základné písanie fungujú v aktívnom okne podľa podpory TrollVNC.
4. Pre spoločné ovládanie označ cieľové telefóny a zapni Spoločné ovládanie. Ovládaj jedno z označených okien. Neoznačené okná reagujú iba samostatne. Zmena výberu spoločné ovládanie vypne. Pred spoločným gestom si skontroluj rovnakú obrazovku a orientáciu. Aplikácia prenáša relatívne súradnice, nerozpoznáva obsah. Rozdielne rozloženie môže aktivovať rôzne tlačidlá. Prenos nemusí byť na milisekundu súčasný.
5. Po výpadku zatvor odpojené okno, klikni na Obnoviť a otvor ho znova. Pri veľkom oneskorení zníž mierku v TrollVNC na 0,5. Rýchly prenos používa RGB565 a kompresiu Zlib s možnosťou nekomprimovaných blokov. Pre plné farby vypni Rýchly prenos a znova otvor okná. Zvuk neprenáša.

## Fotky a videá
1. Otvor [zostavenie pre iPhone](https://github.com/forgames115/iBridge/actions/runs/49372194199). Po úspešnom dokončení sa prihlás na GitHub a v Artifacts stiahni iBridgePhotos-for-signing. Rozbaľ ZIP. IPA vyžaduje podpis platný na každom cieľovom telefóne a inštaláciu, napríklad cez Sideloadly s vlastným účtom. Údaje zadávaj iba lokálne. Projekt vyžaduje iOS 15 alebo novší.
2. Na každom cieli otvor iBridge Photos a povoľ pridávanie do Fotiek. Nechaj aplikáciu otvorenú počas prenosu. Prijíma iba cez lokálny port 49171. Kým beží, môžu sa naň pripojiť aj iné lokálne procesy, preto aplikáciu po importe zavri.
3. Označ USB čísla, klikni na Odoslať fotky a videá a zvoľ jeden alebo viac súborov. Import sa riadi zaškrtávacími políčkami aj pri vypnutom spoločnom ovládaní. Fotky nevyžadujú spustený TrollVNC.
4. JPG, PNG, HEIC, MOV, M4V, MP4 s kodekom podporovaným iOS. Limit 2 147 483 647 bajtov na súbor. Prenos prebieha paralelne medzi zariadeniami, postupne v rámci jedného zariadenia. Každý súbor má kontrolu SHA-256 a úspech vyžaduje potvrdenie PhotoKit. Pri chybe sa dávka na danom zariadení zastaví. Pred opakovaním skontroluj už uložené súbory, aby nevznikli duplikáty.

## Zostavenie a test
V priečinku WindowsUSB spusti build-run.cmd, potom python test_run.py. Test otvorí tri malé skúšobné okná na lokálnom simulátore, overí prenos kliknutí, súradníc a dát. Nepoužíva skutočné telefóny ani PhotoKit. iOS zdroje sú v Photos a zostavenie v .github/workflows/ibridge-photos.yml.