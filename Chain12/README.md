# iBridge Chain · iPhone 12 Pro

Na Windows spusti [iBridgeChain.exe](./iBridgeChain.exe). Pripoj odomknutý iPhone 12 Pro cez USB a zapni TrollVNC. Ovládanie viacerých zariadení patrí do samostatného programu Studio 2.

## Postupy

Vyber kontajner a klikni na **Šablóna** alebo zostav postup cez **Pridať**. Poradie uprav cez **Hore** a **Dole**. Po zmene rozloženia ikon alebo jazyka sa môže rozpoznávanie zastaviť. Pred spustením skontroluj obraz telefónu.

- **Uložiť** uloží návrh bez časovača. **Spustiť teraz** vykoná aktuálne kroky.
- **Naplánovať** používa čas Windows. Prepínač **Denne** zapne opakovanie. Panel musí zostať otvorený a PC v bdelom stave. Termín zmeškaný o viac ako dve minúty sa preskočí.
- **Letový režim · 10 s** čaká na ručné zapnutie a potvrdenie, odpočíta desať sekúnd a čaká na potvrdenie vypnutia.
- **Esc** zastaví aktuálny postup. Na vypnutie časovača použi **Zrušiť čas**.

Plány sú lokálne v `%LOCALAPPDATA%\iBridge12\chains.json`. Nie sú súčasťou repozitára.

## Zostavenie vo Windows PowerShell

```powershell
.\build.ps1
.\iBridgeChain.exe --test | Out-String
```

SHA-256 priloženej zostavy je `0EE97FBA1FA52708736D70F1972BC42AC3B62230CD5A198F3F206F1244F7F574`.
