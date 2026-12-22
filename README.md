# JellyAnimeCalendar

Plugin per Jellyfin **12.4** che aggiunge nella barra in alto due sezioni:
- **Anime Calendar**: le uscite settimanali di AnimeUnity (con dominio modificabile e rilevamento automatico se cambia estensione).
- **Series Calendar**: tutte le serie TV in uscita nei prossimi 7 giorni su ogni piattaforma streaming (Netflix, Prime Video, Disney+, Apple TV+, HBO, Sky, Paramount+, ecc.) tramite le API **TMDB**, con filtro per piattaforma.

Cliccando su qualsiasi anime o serie si apre il modale integrato di **SeerrFin** per fare subito la richiesta su Seerr/Jellyseerr.

## Prerequisiti
Sul server Jellyfin devono essere installati e attivi:
1. **File Transformation** (`IAmParadox27`)
2. **SeerrFin** (`varunaditya-plus/SeerrFin`) configurato con la tua istanza Seerr/Jellyseerr *(se manca, il plugin usa comunque un modale interno di ricerca/richiesta a patto di inserire URL e API Key di Seerr nelle impostazioni)*
3. Una **TMDB API Key (v3) o Token (v4)** per il Series Calendar — se l'hai già messa in **SeerrFin** o in **SeerrHomeCarousel** viene ereditata in automatico, altrimenti la puoi inserire nelle impostazioni del plugin.

## Installazione tramite Repository GitHub
1. Apri Jellyfin -> **Pannello Controllo** -> **Plugin** -> **Repository** -> **+ Nuovo repository**.
2. Inserisci:
   - **Nome repository:** `AnimeCalendar`
   - **URL:**
     ```text
     https://raw.githubusercontent.com/MaybeNotVoid/JellyAnimeCalendar/main/manifest.json
     ```
3. Vai nel **Catalogo**, cerca **AnimeCalendar** e clicca **Installa** (o aggiorna alla versione più recente).
4. Riavvia Jellyfin.

## Come funziona il modale Seerr
- **Series Calendar (TMDB)**: avendo già il `TMDB ID` esatto, al clic si apre subito il modale di **SeerrFin** (`window.seerrFinModal.open`).
- **Anime Calendar (AnimeUnity)**: il plugin risolve il `TMDB ID` tramite `Fribb/anime-lists` (`anilist_id` / `mal_id`), oppure cercando su Seerr/TMDB ripulendo suffissi tipo `Season 2`, `Part 2`, `(ITA)`. Se il match è sicuro apre subito SeerrFin, altrimenti apre una finestra di scelta con ricerca manuale.

## Configurazione
In **Pannello Controllo** -> **Plugin** -> **AnimeCalendar** trovi:
- **Sezioni nella barra in alto**: puoi abilitare/disabilitare separatamente `Anime Calendar` e `Series Calendar`, cambiarne i nomi e la posizione.
- **Impostazioni Series Calendar**: lingua TMDB (`it-IT` / `en-US`), numero massimo di serie al giorno (8–40) ed esclusione di telegiornali, talk show e soap opera.
- **Dominio AnimeUnity**: l'URL base da cui fare scraping (default `https://animeunity.cv`), con rilevamento automatico dei domini di backup e pulsante **Testa / Rileva dominio**.
- **Durata cache**, filtro lingua anime predefinito (`Tutti` / `SUB` / `DUB ITA`), sezione `Indeterminato` e badge stato Seerr sulle card.
- **URL/API Key Seerr e TMDB (opzionali)**: se vuoti vengono letti da SeerrFin (e la chiave TMDB anche da SeerrHomeCarousel), con pulsante **Testa chiave TMDB**.

## Build locale
Richiede `.NET SDK 10`:
```bash
dotnet build Jellyfin.Plugin.AnimeCalendar.sln -c Release
dotnet test Jellyfin.Plugin.AnimeCalendar.sln -c Release
```
