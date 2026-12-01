# T2-scanner

[![Support me on Patreon](https://img.shields.io/badge/Patreon-Support%20my%20work-FF424D?style=flat&logo=patreon&logoColor=white)](https://www.patreon.com/AndersBjarby)

Native mixed reality-app för **Meta Quest 3** i stil med cyborgsynen i Terminator 2. Hela världen blir röd
monokrom, HUD:en glitchar och skriver fram analysen tecken för tecken, och boxar läggs runt det du tittar på.
Säg ett uppdrag ("hitta bilen") så söker den tills målet syns.

Allt körs i headsetet: bilden går direkt från headsetet till OpenRouter. Ingen dator behövs efter installationen.

## Hur det fungerar

- **Röd värld:** Metas passthrough-färgkarta (gråskala → 256 färger) på systemets egen passthrough. Det ger
  ingen fördröjning och fullt synfält. Glitchar byter färgkarta några bildrutor i taget (negativ,
  posterisering, överexponering, bandning), och kantrendering ritar konturer runt världen medan den skannas.
- **Bildanalys:** `PassthroughCameraAccess` (Meta MRUK) → JPEG → OpenRouter `google/gemini-3.1-flash-lite`
  (~2 s, bra boxar). Boxarna projiceras från kamerans exakta pose i tagningsögonblicket och förankras i
  rummet, så de sitter kvar när du rör huvudet. Djupet uppskattas: hela personer utifrån boxens höjd
  (~1,7 m lång), allt annat läggs på 2 m.
- **Röstuppdrag:** mikrofonen spelar in → WAV → samma Gemini-modell tolkar ljudet (svenska eller engelska)
  till ett uppdrag och ett sökmål. Sedan skannar appen automatiskt tills målet hittas.
- **Ljud:** 13 effekter genererade en gång med ElevenLabs (`tools/make-sfx.mjs`) i `app/Assets/T2/Resources/Audio`.

## Kontroller

| Handkontroller | Händer | Gör |
|---|---|---|
| Avtryckare | Nyp | Skanna |
| Håll A / X och prata | Nyp och håll, prata | Definiera uppdrag ("hitta bilen", "find my phone") |
| B / Y | – | Autoskanning av/på |
| Spakklick | – | Avbryt uppdrag |

## Bygga och installera

Kräver Unity 6000.0.66f2 med Android-stöd (skriptet letar i `/Applications/Unity`) och ett Quest 3/3S i
utvecklarläge, anslutet med USB.

```bash
tools/build-apk.sh        # bygger build/T2Scanner.apk och installerar om ett headset är anslutet
```

`OPENROUTER_API_KEY` måste finnas i miljön. Den bakas in i APK:n och tas bort ur projektet direkt efter
bygget. Eftersom nyckeln finns i APK:n ska du inte dela den färdiga filen. Skapa en egen OpenRouter-nyckel
med kreditgräns för appen. Byt modell med `T2_MODEL=...`.

Ljudeffekterna finns redan i repot. Vill du generera om dem: `ELEVENLABS_API_KEY=... node tools/make-sfx.mjs`
(befintliga filer hoppas över; `--only scan` gör om en enskild).

Hela projektuppsättningen (OpenXR, Meta-funktioner, passthrough, behörigheter, scen) är kod i
`app/Assets/T2/Editor/T2Build.cs`, så scenen byggs om vid varje bygge. Ändringar görs i koden, inte i editorn.

**Felsökning:** `adb logcat -s Unity | grep T2` visar appens loggar. Den senast skannade bildrutan sparas,
och kan hämtas med `adb pull /sdcard/Android/data/com.bjarby.t2scanner/files/last_frame.jpg`.

## Mappar

- `app/` — Unity-projektet. Koden ligger i `Assets/T2/Scripts`:
  - `T2App`: tillstånd, kontroller, skanning, uppdrag
  - `HudView`: HUD och glitchar
  - `TargetMarkers`: boxar i rummet
  - `PassthroughFx`: röd värld och glitchar i passthrough
  - `OpenRouterClient`, `Prompts`, `MicRecorder`, `Sfx`
- `web/` — den första webbprototypen. Den är bra som testbänk för prompt och HUD på datorn:
  `cd web && T2_HTTP=1 npm start`, sedan `http://localhost:8440/?src=/test/bild.jpg`.
- `tools/` — `build-apk.sh` och `make-sfx.mjs`.

## Licens

MIT, se [LICENSE](LICENSE). Ett fristående fanprojekt, inte knutet till filmen eller dess rättighetshavare.
