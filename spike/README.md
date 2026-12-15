# M0 — czy GIF wkleja się animowany?

**Wynik (2026-12-15): `hdrop` działa — animowany u odbiorcy w Signal i Teams.** Ten ładunek idzie do MVP.

Cel: ustalić, jaki ładunek schowka daje **animowany** GIF u **odbiorcy** w Teams i Signal (potem Discord, Slack, WhatsApp).

```powershell
cd spike
dotnet build
dotnet run --no-build -- dump                              # co jest teraz w schowku
dotnet run --no-build -- put hdrop test.gif --paste        # 3 s na kliknięcie w pole czatu, potem Ctrl+V
```

Warianty (`put <wariant> <plik.gif>`; bez `--paste` wklejasz ręcznie Ctrl+V):

| Wariant | Co trafia do schowka |
|---|---|
| `hdrop` | CF_HDROP + Preferred DropEffect=copy — **kandydat na MVP** |
| `hdrop-bare` | sam CF_HDROP |
| `hdrop+png` | CF_HDROP + statyczna klatka (CF_DIB/PNG) — kontrola negatywna |
| `html` | CF_HTML z `<img src="data:image/gif;base64,…">` — zapas dla Teams |
| `hdrop+html` | oba |

## Kroki

1. **Punkt odniesienia:** w Eksploratorze Ctrl+C na `test.gif`, wklej do Teams i Signal. `dump` pokaże, co ustawia Eksplorator.
2. Otwórz `probe.html` w Edge, wklej każdy wariant — pokaże, co widzi Chromium (`types`, `files`, podgląd animuje się?).
3. Każdy wariant wklej do aplikacji, **wyślij do siebie/testowego czatu** i sprawdź po stronie odbiorcy.
4. Wpisz wyniki: `A` = animowany inline, `Z` = załącznik (plik), `S` = statyczny, `—` = nic.

| Aplikacja (wersja) | Eksplorator Ctrl+C | hdrop | hdrop-bare | hdrop+png | html | hdrop+html |
|---|---|---|---|---|---|---|
| Teams (nowy) | | | | | | |
| Signal | | | | | | |
| Discord | | | | | | |
| Slack | | | | | | |
| WhatsApp | | | | | | |
| Edge `probe.html` | | | | | | |
