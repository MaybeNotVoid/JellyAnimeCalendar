# JellyAnimeCalendar

Plugin per Jellyfin **12.4** che aggiunge una voce **Anime Calendar** nella barra in alto con le uscite settimanali di AnimeUnity. Quando clicchi su un anime apre il modale integrato di **SeerrFin** per richiederlo al volo su Seerr/Jellyseerr.

Se AnimeUnity cambia dominio, puoi aggiornarlo direttamente dalle impostazioni del plugin (c'è anche il rilevamento automatico che segue eventuali redirect e prova gli altri TLD noti).

## Prerequisiti
Sul server Jellyfin devono essere installati e attivi:
1. **File Transformation** (`IAmParadox27`)
2. **SeerrFin** (`varunaditya-plus/SeerrFin`) configurato con la tua istanza Seerr/Jellyseerr *(se manca, il plugin usa comunque un modale interno di ricerca/richiesta a patto di inserire URL e API Key di Seerr nelle impostazioni)*

## Installazione tramite Repository GitHub
1. Apri Jellyfin -> **Pannello Controllo** -> **Plugin** -> **Repository** -> **+ Nuovo repository**.
2. Inserisci:
   - **Nome repository:** `AnimeCalendar`
   - **URL:**
     ```text
     https://raw.githubusercontent.com/MaybeNotVoid/JellyAnimeCalendar/main/manifest.json
     ```
3. Vai nel **Catalogo**, cerca **AnimeCalendar** e clicca **Installa**.
4. Riavvia Jellyfin.

## Come funziona il modale Seerr
Quando clicchi su un anime nel calendario:
- Il plugin prova prima a trovare il `TMDB ID` esatto tramite `Fribb/anime-lists` usando l'`anilist_id` (o `mal_id`) letto da AnimeUnity.
- Se il titolo è molto recente e non è ancora in lista, cerca su Seerr (e in fallback su TMDB) ripulendo suffissi tipo `Season 2`, `Part 2`, `(ITA)`.
- Se il match è sicuro apre subito il modale di **SeerrFin** (`window.seerrFinModal.open`).
- Se ci sono più risultati dubbi o il titolo non viene trovato subito, apre una finestra di scelta con i candidati e la barra di ricerca manuale.

## Configurazione
In **Pannello Controllo** -> **Plugin** -> **AnimeCalendar** trovi:
- **Dominio AnimeUnity**: l'URL base da cui fare scraping (default `https://animeunity.cv`), modificabile in qualsiasi momento se il dominio cambia.
- **Rilevamento automatico dominio di backup**: se il dominio salvato non risponde, segue redirect e prova gli altri TLD noti (`animeunity.cv`, `animeunity.so`, `animeunity.to`, `animeunity.cc`, `animeunity.bz`). C'è anche il tasto **Testa / Rileva dominio** per controllarlo subito.
- **Nome e posizione** della voce nella barra in alto (dopo SeerrFin, dopo Preferiti o prima di Altro).
- **Durata cache** del calendario (default 30 minuti), filtro lingua predefinito (`Tutti` / `SUB` / `DUB ITA`), toggle per la sezione `Indeterminato` e badge stato Seerr sulle card.
- **URL/API Key Seerr e TMDB (opzionali)**: se li lasci vuoti il plugin li eredita in automatico da SeerrFin.

## Build locale
Richiede `.NET SDK 10`:
```bash
dotnet build Jellyfin.Plugin.AnimeCalendar.sln -c Release
dotnet test Jellyfin.Plugin.AnimeCalendar.sln -c Release
```
