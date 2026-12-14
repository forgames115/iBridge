# iBridge USB pre Windows 10
Samostatný klient. Spusti iBridgeUSB.exe v tomto priečinku. Pôvodný projekt v koreňovom priečinku nepotrebuješ spúšťať. Binárka nie je digitálne podpísaná.
SHA-256: F40D46EA04FBF7D4418D65EFE5970A903567FE8824EABFF35FFCDAEDC6FA294D

## Pripojenie
1. Pripoj jeden odomknutý iPhone dátovým káblom a potvrď dôveru. PC potrebuje Apple Mobile Device Service a .NET Framework 4.8.
2. Vyber jeden z režimov nižšie. Aplikácia pri štarte zisťuje dostupnosť TrollVNC, potom WDA. Tlačidlo Pripojiť zopakuje kontrolu.
3. Po práci klikni na Odpojiť. Samostatne spustenú službu na telefóne vypni aj v telefóne.

### WebDriverAgent pre iOS 16
Potrebuješ platne podpísaný a nainštalovaný [WebDriverAgent](https://github.com/appium/WebDriverAgent) a vývojársky režim. Pri bežiacom WDA na porte 8100 stačí Pripojiť.
Spustiť WDA používa python.exe v PATH s pymobiledevice3 (testovaná CLI verzia 11.50.0). Pri prvom spustení môže stiahnuť vývojársky obraz pre iOS cez internet. Pri chybe spusti v PowerShelli nasledujúce príkazy za sebou, aby si videl presný dôvod. Druhý používaj len po úspešnom pripojení obrazu alebo ak už je obraz pripojený.

    python -m pymobiledevice3 mounter auto-mount
    python -m pymobiledevice3 developer dvt xcuitest com.facebook.WebDriverAgentRunner.xctrunner

Nechaj príkaz bežať a klikni na Pripojiť. WDA môže počúvať aj na Wi-Fi, používaj iba dôveryhodnú sieť alebo po stiahnutí obrazu vypni Wi-Fi na telefóne. Klient používa len USB.
Kliknutie je dotyk, držanie nad 450 ms dlhé stlačenie, ťahanie a koliesko sú gestá. Gestá sa odošlú po uvoľnení. Pravé tlačidlo vráti plochu. Klikni do textového poľa a píš. Obraz sa načítava po snímkach, rýchlosť závisí od telefónu. Zvuk sa neprenáša.

### TrollVNC
Pri aktívnom [TrollVNC](https://github.com/owngoal-dev/TrollVNC) na porte 5901 sa otvorí lokálny TightVNC Viewer z Program Files/TightVNC. Použi lokálnu adresu 127.0.0.1, vypni Bonjour a nastav heslo pre plné ovládanie. Program otvorí jednorazové spojenie len na loopback PC. Heslo zadávaj iba v okne prehliadača VNC.

## Zostavenie a testy
Spusti build.cmd v tomto priečinku. Na test s emuláciou usbmux a WDA treba Python a Pillow. Spusti python test_usb.py. Diagnostiku fyzického USB bez kliknutia spustíš v PowerShelli cez `.\iBridgeUSB.exe --probe | Out-String`.
Test neoveruje podpis WDA, odozvu fyzického displeja ani VNC reláciu.