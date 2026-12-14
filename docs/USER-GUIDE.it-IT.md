# Portal AI Host: guida per l'utente

Portal AI Host esegue un modello di intelligenza artificiale sul tuo PC e lo condivide con le tue app Portal. Le tue
domande e i tuoi file restano sui tuoi dispositivi. Questa guida spiega ogni parte dell'app, cosa fanno le sue
impostazioni e cosa fare quando qualcosa non funziona.

I punti in cui va inserita un'immagine sono contrassegnati con `[screenshot: ...]`.

## Cosa include la versione dello Store

- Scarica ed esegui sul tuo PC modelli di chat e di testo, con un budget di memoria e un posizionamento (scheda grafica, memoria o processore).
- Condividili con le app di Portal su questo PC, con una richiesta di autorizzazione per ciascuna app.
- Una scheda HomeLab che controlla se i server e i dispositivi della tua casa rispondono, e una pagina App per le app complementari di Portal.
- Associa altri dispositivi della tua rete domestica e usa i modelli di questo PC da un portatile.
- Pagina Dispositivi: metti in pausa un dispositivo, limiti giornalieri, ore di silenzio, quali modelli può usare, modalità gioco.
- Due modelli contemporaneamente per un dispositivo attendibile.
- Notifiche, report di arresto anomalo (attivi per impostazione predefinita, si possono disattivare) e i tuoi dati che restano sulle tue macchine.

- Creazione di immagini e video, output MP4 e unione delle clip, oltre all'upscaling video, su PC Intel e AMD (x64).
- Voci: da parlato a testo, risposte vocali e una nuova voce creata da una breve registrazione, solo se la persona ha dato il consenso.
  Le voci richiedono un PC Intel o AMD (x64).
- La chiave di accesso del relay (sezione 13), ora che il servizio relay è aggiornato.

**Non ancora sui PC Arm:** creazione di immagini e video, strumenti video e voci. La chat e la condivisione dei modelli funzionano come su qualsiasi PC.
Audio nei video MP4 usa l'encoder audio incluso in Windows; se il tuo PC non ce l'ha, aggiungi il Windows Media
Feature Pack in Impostazioni > Sistema > Funzionalità facoltative.

**Ricerca nelle librerie fotografiche per significato:** le app che usano l'Host possono chiedergli di descrivere immagini e parole in uno spazio condiviso, così una libreria fotografica si può cercare in base a ciò che c'è nelle foto, in molte lingue. Tutto questo avviene solo su questo PC e richiede un PC Intel o AMD (x64).

## Indice

1. [Avvio rapido](#1-avvio-rapido)
2. [Requisiti di sistema, installazione, aggiornamento e disinstallazione](#2-requisiti-di-sistema-installazione-aggiornamento-e-disinstallazione)
3. [Orientarsi](#3-orientarsi)
4. [Modelli](#4-modelli)
5. [App e autorizzazioni](#5-app-e-autorizzazioni)
6. [Prova](#6-prova)
7. [Impostazioni delle prestazioni](#7-impostazioni-delle-prestazioni)
8. [Notifiche](#8-notifiche)
9. [Consentire ad altri dispositivi di usare questo PC](#9-consentire-ad-altri-dispositivi-di-usare-questo-pc)
10. [Dispositivi su questo PC](#10-dispositivi-su-questo-pc)
11. [Controllo dei modelli e due modelli contemporaneamente](#11-controllo-dei-modelli-e-due-modelli-contemporaneamente)
12. [Usare il PC di casa da un portatile (modalità client)](#12-usare-il-pc-di-casa-da-un-portatile-modalità-client)
13. [Fuori casa: il relay e la chiave di accesso del relay](#13-fuori-casa-il-relay-e-la-chiave-di-accesso-del-relay)
14. [Privacy e report di arresto anomalo](#14-privacy-e-report-di-arresto-anomalo)
15. [Dove vengono salvati i tuoi dati, backup e rimozione](#15-dove-vengono-salvati-i-tuoi-dati-backup-e-rimozione)
16. [Tasti di scelta rapida](#16-tasti-di-scelta-rapida)
17. [Risoluzione dei problemi e FAQ](#17-risoluzione-dei-problemi-e-faq)
18. [In arrivo](#18-in-arrivo)
19. [Supporto](#19-supporto)

---

## 1. Avvio rapido

1. Installa Portal AI Host dal Microsoft Store e aprilo.
2. La finestra di benvenuto controlla il tuo PC (memoria, scheda grafica, spazio su disco libero) e consiglia un modello. Scegli
   **Avvia con le impostazioni consigliate** oppure **Scarica** per scegliere tu il modello. **Scegli dopo** salta questo passaggio.
3. Cerca l'icona nell'area di notifica vicino all'orologio. Portal AI Host resta lì in silenzio, in attesa. Fai clic per vedere subito il suo stato.
4. Apri **Prova** e fai una domanda breve per controllare che il modello funzioni.
5. La prima volta che un'app Portal vuole usare l'IA, una finestra ti chiede se consentirlo o negarlo.

[screenshot: la finestra di benvenuto con il modello consigliato]

Se invece, su un portatile, preferisci usare l'IA del tuo PC di casa, scegli **Usa il mio PC di casa** nella finestra di benvenuto. Vedi la
[sezione 12](#12-usare-il-pc-di-casa-da-un-portatile-modalità-client).

**Gratuito o a pagamento:** Portal AI Host è gratuito. Per nessuna delle funzioni di questa guida servono account, accesso o acquisti.

---

## 2. Requisiti di sistema, installazione, aggiornamento e disinstallazione

### Requisiti

| | Minimo | Consigliato |
|---|---|---|
| Windows | Windows 11 (21H2, build 22000) o successivo, x64 o Arm64 | Uguale |
| Memoria | 8 GB | 16 GB o più (32 GB o più per i modelli grandi) |
| Grafica | Nessuno (in quel caso il modello funziona sul processore, che è più lento) | Una scheda grafica Vulkan con 8 GB di memoria video o più (AMD, NVIDIA o Intel) |
| Spazio su disco libero | 5 GB | 25 GB |

Ogni modello pesa da 2 a 20 GB. I PC Arm64 fanno funzionare il modello sul processore. La connessione a internet serve solo per
scaricare i modelli e per il relay; una volta che un modello è sul tuo PC, funziona offline.

### Installazione

Installa dal Microsoft Store. Non serve nient'altro: niente Python, niente riga di comando, nessun altro software. Il motore AI
fa parte dell'app.

### Avvia con Windows

**Impostazioni > Generali > Avvia con Windows** (impostazione predefinita: disattivato, tranne nella finestra di benvenuto
"Avvia con impostazioni consigliate", che lo attiva). Quando è attivo, Portal AI Host resta in attesa nella barra delle
applicazioni dopo l'accesso, così le app possono usarlo subito.
- Se l'interruttore dice che è disponibile solo nell'app installata, stai usando una copia di sviluppo.
- Se l'hai disattivato in Task Manager (App di avvio), riattivalo lì.
- Se l'ha impostato la tua organizzazione, l'interruttore è bloccato.

### Aggiornamento

Lo Store aggiorna l'app. Dopo un aggiornamento, **Novità** si apre una volta. Puoi riaprirlo dal menu dell'app.
I modelli restano dove sono anche dopo gli aggiornamenti.

### Disinstallazione

Rimuovi l'app in **Impostazioni di Windows > App**. I modelli nella cartella predefinita sono archiviati nei dati
dell'app stessa e vengono rimossi con essa. Una cartella personalizzata per i modelli che hai scelto non viene toccata. Leggi la
[sezione 15](#15-dove-vengono-salvati-i-tuoi-dati-backup-e-rimozione) prima di disinstallare, se vuoi conservare qualcosa.

---

## 3. Orientarsi

Nel pannello a sinistra sono elencate queste pagine. Quando la finestra è stretta, l'elenco si nasconde dietro il pulsante del menu.

| Pagina | A cosa serve | Scorciatoia |
|---|---|---|
| Home | Stato, modello attivo, uso della memoria, l'app che in questo momento sta usando l'IA | Ctrl+1 |
| Modelli | Scarica, usa ed elimina modelli. Due schede: **Modelli** e **Download** | Ctrl+2 |
| Dispositivi e app | Consenti o rimuovi le app di Portal, mettile in pausa, imposta la priorità | Ctrl+3 |
| Dispositivi di questo PC | I computer portatili e i telefoni associati a questo PC (vedi [sezione 10](#10-dispositivi-su-questo-pc)) | Ctrl+4 |
| Prova | Fai una domanda breve al modello | Ctrl+5 |
| HomeLab | I miei server di casa sono in funzione? (vedi [HomeLab](#homelab-i-miei-servizi-di-casa-funzionano)) | |
| App | Trova e apri le app complementari di Portal che funzionano con Host | |
| Impostazioni | Tutto ciò che si può configurare | Ctrl+, |
| Info | Versione, licenze e feedback | F1 |

Nel menu dell'app trovi Impostazioni, Tasti di scelta rapida, Novità e Info.

**Scheda Download.** I modelli che stai scaricando, insieme ai download completati o non riusciti, si trovano nella scheda **Download** della pagina Modelli, così Home resta concentrata su quello che è in esecuzione. Un piccolo badge sulla scheda indica quando c'è qualcosa in corso.

**Pagina App.** Elenca le app complementari di Portal installate su questo PC, con un pulsante per aprire ciascuna di esse, e suggerisce quelle che non hai ancora. **Aggiorna** ricontrolla e **Ripristina suggerimenti ignorati** riporta i suggerimenti che hai chiuso.

**Impostazioni** si apre su una pagina principale con le schede di stato in tempo reale e una casella di ricerca, seguita da un breve elenco di argomenti: IA di questo PC, Velocità e memoria, Modelli e archiviazione, Altri dispositivi, Aspetto e stile, Privacy, Funziona con e Accesso degli strumenti. Le opzioni meno comuni si trovano in **Regolazione avanzata** e ogni argomento ha un pulsante **Ripristina predefiniti**. I nomi più vecchi usati in questa guida corrispondono a questi argomenti: Prestazioni è in Velocità e memoria, Aspetto è in Aspetto e stile, mentre Generali, Notifiche e le impostazioni di Sistema si trovano con la casella di ricerca.

**Barra di aggiornamento.** Nella versione dello Store, una barra in alto ti avvisa quando Microsoft Store ha una versione più recente, con un pulsante che apre la pagina dello Store. Chiudila per nasconderla. L'app non scarica né installa nulla da sola.

**Home** mostra se l'IA è Pronto, Sta rispondendo, Preparazione del modello in corso, in Riposo (il modello si riattiva quando un'app
lo richiede) oppure se non ha ancora un modello. **ADESSO** mostra quale app sta ricevendo una risposta e quante parole al secondo, più o
meno. Mostra anche quanta memoria e quanta memoria video usa il modello, e un pulsante **Carica ora** / **Scarica ora**. **OGGI** conta
le richieste di ogni app. Una scheda sullo stato dice "Tutto in ordine" oppure elenca ciò che richiede attenzione, con una soluzione con un solo clic come
Carica il modello, Riavvia il motore, Verifica file o Apri impostazioni delle prestazioni.

[screenshot: pagina Home mentre un'app sta usando il modello]

L'icona nell'area di notifica apre un piccolo pop-up: modello, memoria, ultima richiesta e coda, con **Apri app** e **Scarica modello**.

[screenshot: il pop-up dell'area di notifica]

Se il programma host non è in esecuzione, Home offre **Avvia Portal AI Host**. Se si è chiuso in modo imprevisto più di una volta, una
barra di **Modalità provvisoria** segnala che è stato avviato con impostazioni prudenti. Le tue app funzionano comunque; riavvia il PC se il problema si ripete.

---

## 4. Modelli

Un modello è l'AI che fa il lavoro. **Modelli** (Ctrl+2) elenca quelli che hai e quelli che puoi aggiungere.

### Modello consigliato

Al primo avvio e nella pagina Home viene consigliato "il modello migliore per questo PC", con una motivazione semplice, basata sulla tua memoria,
sulla memoria video e sullo spazio libero su disco. Quando diventa disponibile uno migliore, una barra mostra **È disponibile un modello migliore**.
Il modello attuale resta fino a quando il nuovo non è pronto, e sei tu a decidere quando rimuovere quello vecchio.

### Scarica un modello

1. Apri **Modelli**. Scegli un modello in **Modelli che puoi aggiungere**.
2. Premi **Scarica**. Una barra mostra l'avanzamento e il tempo rimanente.
3. **Pausa** e **Riprendi** quando vuoi. **Interrompi** scarta la parte già scaricata (dopo una conferma).
4. L'host controlla i file scaricati prima di usarli.
5. Quando ha finito, premi **Usa questo modello**.

L'avanzamento di ogni download è visibile nella scheda **Download** della pagina Modelli. I download possono essere ripresi dopo un riavvio e vengono controllati file per file. Un download richiede spazio libero sufficiente; se non c'è,
la pagina indica quanto manca e offre **Cambia cartella nelle Impostazioni**. Il PC resta attivo finché un download è in corso
(Impostazioni > Prestazioni, attivo per impostazione predefinita).

[screenshot: Pagina Modelli con un download in corso]

Un modello contrassegnato da "Questo modello potrebbe essere troppo grande per questo PC" può comunque essere scaricato, ma potrebbe funzionare lentamente o non essere adatto.

### Dettagli, verifica file, scarica di nuovo, rimuovi

- **Dettagli** mostra a cosa serve il modello, cosa tenere presente, la memoria di cui ha bisogno, la licenza, quando è stato usato
  l'ultima volta e quanto spazio occupa.
- **Verifica file** ricontrolla un modello su disco. Non elimina mai nulla. Un modello danneggiato viene contrassegnato come **Danneggiato**.
- **Scarica di nuovo** (per un modello danneggiato) rimuove la copia danneggiata e lo scarica di nuovo. Non viene eliminato nient'altro.
- **Rimuovi** elimina un modello da questo PC dopo una conferma che indica quanto spazio si libera. Se il modello è in uso,
  l'host lo scarica prima dalla memoria e chiede quale modello usare dopo. Vengono eliminati solo i file scaricati dall'host.

### Aggiungi il tuo modello

**Aggiungi modello** ti permette di scegliere un file `.gguf`. L'host ne crea una copia nella cartella dei modelli. L'originale
non viene mai modificato o spostato. La riga è contrassegnata come **Aggiunto da te**, e l'host non può stimare quanta memoria serve, quindi
prova e vedi. **Rimuovi** su un modello di questo tipo elimina solo la copia dell'host.

### Usare i modelli già presenti su questo PC (in loco, sola lettura)

Portal AI Host può anche individuare i modelli `.gguf` che hai già in altre app senza copiarli:

- **Controllo automatico all'avvio:** un rapido controllo in background (fino a 3 secondi) cerca in posizioni note Ollama, LM Studio,
  la cache di Hugging Face, Jan, GPT4All, ComfyUI e tutte le cartelle che hai aggiunto. I modelli trovati mostrano un badge
  con l'origine (ad esempio **Da Ollama** o **Da LM Studio**).
- **Cerca modelli:** nella pagina **Modelli** analizza le unità alla ricerca di file `.gguf` e `.safetensors` di almeno
  100 MB (fino a 60 secondi, con una barra di avanzamento e il pulsante **Annulla**). Vengono ignorate Windows, Program Files,
  `$Recycle.Bin`, le cartelle di sistema e i segnaposto cloud di OneDrive.
- **Scegli cartella** e **Impostazioni > Modelli > Altre cartelle di modelli:** scegli una cartella da monitorare alla ricerca
  di modelli oppure visualizza e rimuovi le cartelle monitorate nelle Impostazioni.
- **Sola lettura e sul posto:** i file individuati non vengono mai copiati, spostati, rinominati, modificati o eliminati. I formati
  non supportati (come `.safetensors` o i file `.gguf` dedicati solo alla diffusion) appaiono in grigio con il motivo in un tooltip. Se un file
  scompare dal disco, viene contrassegnato come **Mancante**; scegliere **Rimuovi dall'elenco** fa solo dimenticare il percorso.
### Preset LoRA e Veloce (Lightning)

- **Filtro LoRA:** in **Modelli**, scegli il chip del filtro **LoRA** per vedere gli adapter LoRA. I file LoRA locali
  (`.safetensors`, `.ckpt`, `.pt`) trovati nelle tue cartelle `loras` (Host `<models>\loras` e ComfyUI `models\loras`) vengono
  mostrati in sola lettura e sul posto, senza copiare, spostare o modificare i file originali.
- **Corrispondenza con il modello base:** ogni LoRA registra la famiglia di modelli base a cui è destinato (ad esempio `SDXL`, `Wan 2.1`, `Wan 2.2`
  o `Qwen-Image`). I job di generazione di immagini e video supportano fino a 8 LoRA con intensità `0.0`–`2.0` e bloccano
  con un errore le combinazioni non corrispondenti di modello base prima dell'esecuzione.
- **Preset Veloce (Lightning):** i modelli supportati per immagini e video mostrano un interruttore **Veloce (Lightning)** in **Modelli**, e
  i job di immagini e video accettano `speed_preset: "fast_lightning"`. Usare `speed_preset: "fast_lightning"` imposta passi e CFG
  sui valori documentati del LoRA (4 passi, CFG 1.0, sampler `euler` per SDXL, Wan 2.1 e Wan 2.2; più Qwen-Image
  nelle build Personal) e allega il LoRA Lightning corrispondente quando viene trovato nelle tue cartelle `loras`.
- **Store o build Personal:** le voci del catalogo e i preset non commerciali o con licenza poco chiara (come Qwen-Image
  Lightning con la Qwen Research License) sono disponibili solo nelle build Personal ed esclusi dal catalogo della build Store
  e dai preset Lightning; i file LoRA trovati localmente restano visibili in sola lettura.

### Libera spazio

**Libera spazio** elenca i residui creati dalla stessa app: download non completati che non stanno venendo ripresi, vecchie copie rimaste dopo lo
spostamento dei modelli e modelli che un controllo ha rilevato danneggiati. Confermi tu prima che qualcosa venga rimosso. I modelli che usi e i file che
hai aggiunto tu non vengono mai elencati. I download non completati che puoi ancora riprendere vengono conservati per una settimana.

### Cartella dei modelli e spostamento dei modelli

**Impostazioni > Cartella dei modelli** definisce dove finisce ogni nuovo download. Lasciala vuota per usare la cartella predefinita; digita un percorso completo come
`D:\Models` e premi Enter. I modelli già scaricati non vengono spostati né eliminati. Restano dove sono e restano elencati.
Per spostarli, accetta **Sposta lì i miei modelli**. Vengono copiati, controllati e solo alla fine le vecchie copie vengono rimosse. Il
modello in uso viene scaricato dalla memoria durante l'operazione e **Annulla spostamento** lascia tutto dov'era.

### Budget di memoria e barre

Le barre del **Budget di memoria** nella pagina Modelli mostrano la RAM e la memoria della scheda grafica: quanto usano i modelli caricati, quanto è
riservato mentre un modello si carica e quanto è libero rispetto ai tuoi limiti (vedi
[sezione 7](#7-impostazioni-delle-prestazioni)). Un caricamento che supererebbe il limite di memoria viene rifiutato con un motivo chiaro, prima che
qualcosa venga interrotto.

[screenshot: le barre del Budget di memoria con due modelli caricati]

### Posizionamento: scheda grafica, memoria o solo processore

Dove viene eseguito un modello lo decide **Impostazioni > Prestazioni > Esegui su** (Automatico, Scheda grafica, Processore). Un modello che
non rientra nella scheda grafica viene eseguito in parte sul processore (più lentamente). Vedi anche il posizionamento del singolo modello nella
[sezione 11](#11-controllo-dei-modelli-e-due-modelli-contemporaneamente), che include **Solo processore**.

### Limiti e gratuito rispetto a pagamento

- Tutti i modelli dell'elenco sono gratuiti per uso commerciale (licenze Apache 2.0 o MIT); ogni modello mostra la propria licenza.
- I modelli vengono scaricati dalle pagine dei publisher su Hugging Face. L'host accetta solo un elenco di modelli attendibile e firmato.
  Se non riesce a caricare quell'elenco, una barra mostra **Elenco modelli non disponibile**; i modelli già presenti su questo PC funzionano comunque.

### Risoluzione dei problemi

- *Nessun modello da scaricare nell'elenco:* controlla la connessione a Internet e premi **Riprova** in Home.
- *Il download si interrompe:* premi **Riprendi**; se lo spazio libero è poco, libera spazio o cambia cartella.
- *Il modello "potrebbe essere troppo grande":* scegline uno più piccolo oppure riduci il caricamento in Impostazioni > Prestazioni.

---

## 5. App e autorizzazioni

Apri **Dispositivi e app** (Ctrl+3).

- **In attesa della tua risposta:** un'app che ha chiesto di usare l'AI compare qui e come richiesta ("Vuoi consentire a Voice Portal di usare l'AI su questo
  PC?"). Scegli **Consenti**, **Non consentire** o **Decidi più tardi**. La richiesta indica se l'app è un'App Portal verificata,
  un'app installata che non è un'app Portal oppure se non è verificata (in questo caso Specifica da dove viene avviata; consentiala solo se
  l'hai avviata tu).
- **App che possono usare il tuo host AI:** per ogni app consentita vedi le richieste di oggi e quando è stata usata l'ultima volta.
  - **Pausa** rifiuta le nuove richieste finché non la riattivi; l'app mantiene l'accesso.
  - **Priorità** (Alta, Normale, Bassa) stabilisce chi passa per primo quando più app fanno richieste insieme. Le richieste interattive passano
    prima dei lavori in batch e una richiesta in attesa da troppo tempo sale di livello, così un'app con priorità bassa non resta mai senza risposta.
  - **Rimuovi accesso** blocca l'app finché non la consenti di nuovo. **Annulla** appare per un istante.

Le app devono chiedere prima di poter usare l'host. L'host è in ascolto solo su questo PC, a meno che non attivi la condivisione con altri dispositivi
(sezione 9).

[screenshot: pagina Dispositivi e app con un'app in attesa e un'app consentita]

Sviluppatori: l'host offre un'API locale compatibile con OpenAI all'indirizzo `http://127.0.0.1:41870` (chat completions con streaming,
embeddings, elenco dei modelli). Vedi `api-v1.md`.

**Dove viene salvato:** le app consentite e i loro token sono conservati nella cartella dati dell'host, protetta per il tuo utente Windows.
Rimuovere l'accesso di un'app elimina anche il suo token.

### Accesso degli strumenti

L'accesso degli strumenti permette a uno script, a un editor o a un programma da riga di comando di questo PC di usare l'AI direttamente, senza passare da un'app. È disattivato per impostazione predefinita. Apri **Impostazioni > Accesso degli strumenti**, attivalo e scegli **Crea token**. Controlla il nome e i limiti (che cosa il token potrà fare e, se vuoi, quando smetterà di funzionare), poi crealo. Il token viene mostrato una sola volta, quindi copialo nel strumento. I token funzionano solo su questo PC, mai da altri dispositivi. **Revoca** blocca subito lo strumento; il token resta nell'elenco, in grigio.

### Funziona con

«Funziona con» consente a questa app di usare i modelli di altre app già in esecuzione su questo PC, come Ollama, LM Studio o Jan. È disattivato per impostazione predefinita. Apri **Impostazioni > Funziona con**, attiva **Usa le app che ho già** e scegli **Cerca di nuovo** per vedere quali di queste app sono in esecuzione. Scegli **Aggiungi** accanto a quelle che vuoi, oppure **Aggiungi manualmente** per digitare un indirizzo come 127.0.0.1:8080. Queste app funzionano tramite l'indirizzo che pubblicano su questo PC e vengono accettati solo gli indirizzi di questo PC. Se un'app richiede una chiave API, incollala una volta: resta su questo PC, protetta per il tuo account Windows, e non viene più mostrata. Ogni app mostra se è in esecuzione e quanti modelli ha, e cosa può fare ciascun modello è descritto a parole; quando un'app non lo indica, compare “Non segnalato da questa app”, e puoi selezionare tu l'abilità se sai che il modello ce l'ha. Poi apri **Dispositivi e app** e attiva **Usa i modelli delle app che esegui, come Ollama** per ogni app che consenti; è disattivato per impostazione predefinita. **Rimuovi** elimina solo la connessione e non cancella nulla nell'altra app. Questa app non è collegata a queste app; i loro nomi servono solo a indicare quali app può usare.

### Editor e app di chat (MCP), solo per la versione personale

La versione personale include un piccolo programma, `portal-ai-host-mcp.exe`, che consente agli editor e alle app di chat che supportano MCP di usare i modelli su questo PC. Apri **Impostazioni > Accesso degli strumenti**. Nella scheda **Editor e app di chat (MCP)**, scegli **Crea token per MCP** (seleziona chat ed embeddings, e tu lo controlli prima che il token venga creato), poi scegli **Copia config** e incolla il testo nelle impostazioni MCP dell'app. Metti il tuo token dove il testo dice “incolla qui il token dei tuoi strumenti”: il testo copiato non contiene mai un token. La scheda mostra dove si trova il programma; se non è accanto all'app, è incluso nella versione personale. Il programma raggiunge solo questo PC e **Revoca** in Accesso degli strumenti lo blocca subito.

---

## 6. Prova

**Prova** (Ctrl+4) controlla che il modello funzioni. Scrivi una domanda breve e premi **Chiedi** (oppure Ctrl+Enter). **Interrompi** termina la
risposta, **Cancella** svuota la pagina. Vengono proposte delle domande di esempio. Ti mostra quanto tempo sono passati per le prime parole e la velocità in
token al secondo. Nulla di quello che scrivi qui viene salvato.

[screenshot: Prova con una risposta e la riga dei tempi]

---

## 7. Impostazioni delle prestazioni

**Impostazioni > Prestazioni** evita che l'AI rallenti il tuo PC. Le modifiche si applicano subito; un modello che non ci sta più
viene ricaricato con i nuovi limiti o scaricato (resta su disco). **Ripristina predefiniti** riporta la sezione ai valori iniziali.

| Impostazione | Cosa fa | Predefinito |
|---|---|---|
| Prestazioni | Un preset: **Silenziosa** (circa metà della velocità, il PC resta reattivo), **Bilanciata** (buona velocità, i tuoi programmi vengono prima), **Veloce** (risposte più rapide, gli altri programmi possono rallentare), **Personalizzata** | Bilanciata |
| Memoria massima per l'AI | L'AI non usa mai più memoria di questa | 80% della memoria del PC |
| Lascia sempre libero | Memoria lasciata libera per i tuoi altri programmi | Impostato dal preset |
| Esegui su | **Automatico** (scheda grafica quando aiuta), **Scheda grafica** (la più veloce, se il modello ci sta), **Processore** (più lento, lascia la scheda grafica libera per i giochi) | Automatico |
| Memoria grafica per l'AI | Un tetto alla memoria grafica che l'AI può usare | Impostato dal preset |
| Core del processore | Meno core mantengono il PC reattivo | Impostato dal preset |
| Priorità | **Bassa** (prima il tuo lavoro) o **Normale** | Bassa |
| Uso massimo del processore | Un tetto all'uso del processore | Nessun limite (100%) |
| Rallenta quando | L'AI lavora con la priorità più bassa e usa al massimo metà del processore, poi torna alla normalità quando finisce. Scegli tra: è in esecuzione un gioco o un programma a schermo intero, il PC è a batteria, un'app di Portal è occupata con lavoro in tempo reale come la dettatura | Programma a schermo intero, batteria e app occupata sono attivi |

**Pianificazione batch in background** (nell'argomento Velocità e memoria) controlla il lavoro in background messo in coda:
mettilo in pausa mentre il PC è a batteria, mettilo in pausa mentre giochi o fai lavoro grafico pesante e, se vuoi, eseguilo
solo di notte in una fascia oraria che scegli. La chat interattiva, la dettatura e le app che stai usando non aspettano mai.
I lavori di immagini e video che erano in corso quando l'Host si è riavviato riprendono dopo.

Sotto **Libera memoria quando inattivo** in **Impostazioni > Generali** scegli **Mantieni il modello caricato**, **Dopo 5 minuti**
o **Dopo 10 minuti** (10 minuti per default, 5 a batteria). Il modello si carica di nuovo la volta successiva che un'app lo richiede.
Lasciarlo caricato risponde più in fretta, ma usa memoria in continuazione.

I suggerimenti del cursore ti dicono se la memoria scelta fa stare un modello tutto sulla scheda grafica, in parte sul processore
oppure solo sul processore, e ti propongono un modello più piccolo quando quello attuale non ci sta più.

[screenshot: Impostazioni > Prestazioni]

**Risoluzione dei problemi:** risposte lente su un PC con scheda grafica di solito significano che il modello occupa solo in parte la
scheda grafica. Scegli un modello più piccolo oppure aumenta Memoria grafica per l'AI. Se durante l'uso il PC va a scatti, scegli Silenziosa o riduci Uso massimo del processore.

---

## 8. Notifiche

**Impostazioni > Notifiche** controlla i messaggi brevi di Windows che compaiono quando c'è bisogno di te e la finestra è
chiusa. Restano silenziosi mentre un programma a schermo intero è in primo piano e non si ripetono mai più di una volta ogni pochi minuti.

| Opzione | Significato |
|---|---|
| Un download di modello termina o non riesce | Attivo per impostazione predefinita |
| Un'app chiede l'approvazione | Attivo per impostazione predefinita |
| Il motore AI si arresta o un controllo non riesce | Attivo per impostazione predefinita |
| Un dispositivo si associa o si connette da fuori casa | Attivo per impostazione predefinita (gli avvisi della [sezione 10](#10-dispositivi-su-questo-pc)) |

Puoi disattivarli uno alla volta. **Ripristina predefiniti** nella stessa pagina li riporta allo stato iniziale.

---

## 9. Consentire ad altri dispositivi di usare questo PC

**Impostazioni > Altri dispositivi.** Disattivo per impostazione predefinita. Quando è attivo, il tuo portatile o un altro PC
della rete domestica possono chiedere di usare l'AI di questo PC. Un dispositivo deve prima essere associato con un codice
e ogni app su di esso ha comunque bisogno della tua approvazione.

### Associa un dispositivo

1. Attiva **Consenti ad altri dispositivi di usare l'AI di questo PC**. Windows potrebbe chiedere di consentire una regola di rete.
2. Tocca **Associa un dispositivo**. Vengono mostrati un codice e un codice QR, e **Copia collegamento** copia un collegamento di associazione.
3. Sull'altro dispositivo apri l'app Portal (o Portal AI Host in modalità client, [sezione 12](#12-usare-il-pc-di-casa-da-un-portatile-modalità-client)), scegli di connetterti a un PC, quindi inquadra il codice, digitalo o incolla il collegamento.
4. Prima di inviare qualsiasi cosa, verifica di stare parlando con questo PC, poi mostra il nome del PC e un'impronta da confermare.

Il codice funziona una sola volta, per 5 minuti, per un solo dispositivo. I tentativi errati lo esauriscono; creane uno nuovo
con **Associa un dispositivo**. **Annulla associazione** lo termina.

[screenshot: il codice di associazione e il codice QR]

### Dispositivi associati

Ogni dispositivo associato è elencato con l'ora dell'ultimo utilizzo e un pulsante **Rimuovi**. Rimuovere un dispositivo ne
interrompe subito l'accesso e le richieste in corso terminano. Per tornare deve associarsi di nuovo. Possono essere associati
al massimo **16** dispositivi.

### Altre impostazioni in questa scheda

- **Raggiungi anche questo PC fuori casa** (il relay), vedi [sezione 13](#13-fuori-casa-il-relay-e-la-chiave-di-accesso-del-relay). Predefinito: attivo quando Altri dispositivi è attivato.
- **Chiave di accesso del relay**, vedi la sezione 13. Predefinito: disattivato.
- **I dispositivi possono sostituire i modelli**, vedi [sezione 11](#11-controllo-dei-modelli-e-due-modelli-contemporaneamente). Predefinito: disattivato.

**Che cosa passa sulla rete:** le richieste e le risposte viaggiano cifrate tra i tuoi dispositivi. La connessione sulla rete
domestica usa un certificato che il dispositivo ha salvato in memoria al momento dell'associazione. Nulla finisce su un nostro
server, a parte il relay cieco, e solo se lo vuoi (sezione 13).

**Risoluzione dei problemi:** *Un dispositivo non trova questo PC:* controlla che entrambi siano sulla stessa rete, che questo
PC sia attivo e che l'host sia in esecuzione. *Il codice risulta "sbagliato" o "esaurito":* creane uno nuovo. *"Non sei sulla
tua rete domestica":* associa il dispositivo una volta a casa, prima di tutto.

---

## 10. Dispositivi su questo PC

Nella pagina **Dispositivi di questo PC** trovi una scheda per ogni laptop associato. È il posto in cui vedere cosa sta facendo ogni laptop ed eventualmente limitarlo.

[screenshot: Dispositivi su questo PC con due schede di dispositivo]

### Cosa mostra una scheda

- Lo stato (Online, Inattivo, Non in linea), il percorso (Rete domestica o Relay (fuori casa)) e quando è stato visto l'ultima volta.
- Che cosa sta eseguendo in questo momento e cosa è in attesa.
- Le richieste e i token di oggi, con un istogramma di 7 giorni, per app.
- Il modello in uso, chi lo ha caricato, la velocità in token al secondo e il tempo fino al primo byte.

### Controlli

| Controllo | Cosa fa |
|---|---|
| Pausa / Riprendi | Mette in pausa tutto il dispositivo o una delle sue app. Il laptop riceve una risposta di "pausa" chiara e usa il proprio fallback, se ne hai configurato uno. |
| Rinomina | Cambia il nome mostrato per il dispositivo |
| Limiti | Priorità, limiti giornalieri, orari di silenzio e modelli consentiti (più avanti) |
| Controllo dei modelli (interruttore) | Permette a questo dispositivo di caricare e scaricare modelli. Vedi [sezione 11](#11-controllo-dei-modelli-e-due-modelli-contemporaneamente) |
| Riprendi | Scarica il modello caricato da questo dispositivo. Torna la scelta di Questo PC. Nessun file di modello viene toccato. |
| Dimentica | Rimuove il dispositivo. L'accesso si interrompe subito e la cronologia di utilizzo viene eliminata. I modelli non vengono toccati. |

**Limiti** (sotto il pulsante **Limiti** della scheda, poi **Salva**):

- **Stessa priorità delle app di questo PC.** Disattivo (impostazione predefinita): le app di Questo PC passano per prime. Attivo: il dispositivo fa fila alla stessa stregua.
- **Richieste al giorno** e **Token al giorno.** Impostazione predefinita: nessun limite. Quando si esauriscono, al dispositivo viene detto di tornare dopo la mezzanotte di Questo PC.
- **Orari di silenzio**, con **Dalle** e **Alle** (ora di Questo PC). In quelle fasce orarie il dispositivo non riceve risposte. Impostazione predefinita: disattivo.
- **Modelli che questo dispositivo può usare.** Impostazione predefinita: tutti i modelli.

### Modalità gioco

In cima alla pagina. **Impostazione predefinita: disattivo.** Se la attivi, alle chiamate degli altri dispositivi viene detto che Questo PC è occupato mentre stai giocando, così i giochi tengono la scheda grafica. Questo PC è considerato in "modalità gioco" quando Windows segnala un gioco a schermo intero, oppure quando un altro programma tiene occupato il motore 3D della scheda grafica al 40% o più per circa 10 secondi: quindi contano anche i giochi in finestra o a schermo senza bordi. Il conteggio si interrompe circa 30 secondi dopo la fine del carico. Se i contatori grafici non sono disponibili sul tuo PC, viene usato solo il controllo dello schermo intero. Il laptop usa allora il fallback configurato nelle proprie impostazioni.

### Avvisi

Compare una notifica di Windows quando un nuovo dispositivo si associa e quando un dispositivo si connette tramite il relay da fuori casa. Disattivale con **Impostazioni > Notifiche > Un dispositivo si associa o si connette da fuori casa**.

### Dati

I numeri di utilizzo sono solo conteggi (richieste e token per app al giorno, con 7 giorni di conservazione). Non viene salvato alcun testo di prompt o di risposta.
**Dimentica** elimina il file di utilizzo di quel dispositivo e nient'altro.

---

## 11. Controllo dei modelli e due modelli contemporaneamente

Per impostazione predefinita, un laptop associato usa il modello che Questo PC ha caricato. Puoi però concederne di più a un dispositivo.

### Controllo dei modelli

**Impostazioni > Altri dispositivi**, nella riga del dispositivo: **Controllo dei modelli** (impostazione predefinita: Disattivo). Se lo attivi, il laptop può:
- caricare e rimuovere dal caricamento i modelli installati su Questo PC,
- scegliere dove eseguire un modello (Automatico, Scheda grafica, Memoria di sistema o Solo processore),
- scegliere quale dei modelli di Questo PC usi ciascuna delle sue app.

Non può mai scaricare, rimuovere, controllare o importare modelli, cambiare le impostazioni o toccare i tuoi file, con o senza l'autorizzazione.
Se lo disattivi, la prossima chiamata dal dispositivo viene rifiutata. Rimuovere il dispositivo rimuove anche l'autorizzazione e riassociarlo non la
ripristina.

Questo PC mostra chi ha caricato cosa: "Caricato da <device>: <model> (scheda grafica)". **Riprendi** (nella scheda e in Impostazioni)
rimuove dal caricamento il modello caricato da un dispositivo. La scelta di Questo PC torna in primo piano e viene caricata alla richiesta successiva.

### Due modelli contemporaneamente

Con il Controllo dei modelli, un laptop può mantenere caricato su Questo PC un secondo modello, per esempio uno sulla scheda grafica e uno nella
memoria di sistema.
- Il tuo modello resta nel primo slot. Il modello di un dispositivo va nel secondo slot, così il dispositivo non scarta mai il tuo modello solo per
  ottenere il proprio.
- Ogni slot ha la sua coda, quindi due modelli possono rispondere nello stesso momento. Una richiesta che indica il secondo modello va a quello;
  tutto il resto va al tuo.
- Prima di caricare, l'host calcola quanto l'altro slot sta già usando rispetto ai tuoi limiti. Un secondo modello che non ci sta viene
  rifiutato ("memoria insufficiente"). Non si interrompe nulla senza avvisarti.
- Le tue scelte hanno sempre la priorità. Se scegli un altro modello, ne rimuovi uno dal caricamento o il tuo modello ha bisogno della memoria, il modello
  del dispositivo viene interrotto e il dispositivo ne viene avvisato.
- Il secondo modello di un dispositivo non resta caricato per sempre; si rimuove dal caricamento come qualsiasi altro quando è inattivo.
- **Solo processore** esegue un modello senza livelli grafici, usando circa metà del processore, per esempio un modello di supporto sul
  processore mentre un altro usa la scheda grafica.

[screenshot: pagina Modelli con due modelli caricati da proprietari diversi]

### I dispositivi possono sostituire i modelli

**Impostazioni > Altri dispositivi > I dispositivi possono sostituire i modelli** (impostazione predefinita: Disattivo). Disattivo: un dispositivo non può rimuovere dal caricamento un modello che stanno
usando le tue app. Attivo: può farlo e le tue app ricaricano il loro modello alla richiesta successiva. Con due dispositivi, il primo che carica
mantiene il proprio modello.

---

## 12. Usare il PC di casa da un portatile (modalità client)

La modalità client fa sì che Portal AI Host su un portatile usi l'AI di un altro tuo PC invece di eseguire un modello da sé. Le app sul portatile funzionano come sempre.

### Configurazione

1. Sul PC di casa, attiva **Consenti ad altri dispositivi di usare l'AI di questo PC** e premi **Associa un dispositivo** ([sezione 9](#9-consentire-ad-altri-dispositivi-di-usare-questo-pc)). Premi **Copia collegamento** e invia il link al portatile.
2. Sul portatile, apri **Impostazioni > PC di casa** (oppure scegli **Usa il mio PC di casa** nella finestra di benvenuto).
3. In **Dove viene eseguita l'AI**, scegli **Usa il mio PC di casa**. Si apre una finestra **Usa il mio PC di casa**. Incolla il link con **Incolla link**, premi **Avanti**, controlla il nome e l'impronta del PC, poi **Associa**. Dai un nome al portatile.
4. La schermata Home mostra ora il nome del PC e uno stato: **Connesso - rete domestica**, **Connesso - tramite relay**, **Connessione in corso...** oppure **Non raggiungibile**.

[screenshot: la finestra di associazione sul portatile]

### Impostazioni (Impostazioni > PC di casa)

| Impostazione | Scelte | Predefinito |
|---|---|---|
| Dove viene eseguita l'AI | Questo PC / Usa il mio PC di casa | Questo PC |
| Se il PC di casa non è raggiungibile | **Nessuno** (le app usano la loro AI integrata) / **Usa il modello di questo portatile** (caricato su richiesta) | Nessuno |
| Connessione fuori casa | **Automatico** / **Manuale** (in questo caso un interruttore **Usa il relay** vale solo per questa sessione e si resetta alla chiusura dell'app) | Automatico |

- La prima volta che il PC di casa non è raggiungibile ti viene chiesto una sola volta cosa fare; puoi cambiarlo qui in qualsiasi momento.
- **Associa PC** associa di nuovo; **Dissocia** dimentica il PC (i modelli e i download restano come sono); **Cambia PC** (nella schermata Home) apre queste impostazioni; **Esegui l'AI qui** (nella schermata Home) esce dalla modalità client e mantiene l'associazione salvata.
- Se il PC di casa ha concesso il Controllo dei modelli, compare **Modelli su <nome del PC>** con i pulsanti Carica, Scarica e di posizionamento, più **Modello del PC per ogni app**. Senza questa autorizzazione, la pagina mostra "Chiedi al proprietario di <nome del PC> di attivare il Controllo dei modelli per questo portatile".
- Un portatile in modalità client non accetta connessioni da altri dispositivi e non può fare da passaggio verso il tuo PC di casa.

### Cosa succede ai modelli del portatile

Quando entri nella modalità client, il modello caricato sul portatile viene scaricato per liberare memoria. I file dei modelli, i download e la cartella dei modelli non vengono toccati. Uscendo, il modello viene ricaricato quando serve.

### Risoluzione dei problemi

- **Non raggiungibile:** controlla che il PC di casa sia acceso e sulla stessa rete, oppure attiva il relay.
- **"Questo portatile è stato rimosso dal PC":** il PC di casa lo ha rimosso. Scegli **Associa di nuovo**.
- **"L'identità di <PC> è cambiata":** il certificato del PC non corrisponde più a quello salvato dal portatile. Se non te lo
  aspettavi, non associa di nuovo. Altrimenti dissocia, poi associa di nuovo.
- **L'associazione dall'esterno non funziona:** associa prima una volta a casa; il link di associazione deve puntare a un indirizzo della tua rete di casa.
- **In pausa, fasce di quiete, un gioco in esecuzione o un limite giornaliero esaurito:** il PC spiega al portatile il motivo; il portatile usa la sua soluzione alternativa.

**Dove viene salvato:** il portatile conserva l'associazione nella cartella dati dell'host, in `client\`. La chiave del dispositivo e i token
sono protetti per il tuo utente Windows. **Dissocia** li rimuove. I backup della cartella non possono essere ripristinati su un altro utente Windows.

---

## 13. Fuori casa: il relay e la chiave di accesso del relay

Il relay consente a un dispositivo associato di raggiungere il tuo PC da qualsiasi posto. **Impostazioni > Altri dispositivi > Raggiungi anche questo PC fuori
casa.**

- Il tuo PC si connette a un piccolo servizio di relay. Il relay trasmette solo byte criptati che non può leggere e non conserva alcun
  contenuto. Ogni dispositivo deve comunque essere associato e firma ogni richiesta.
- La riga di stato mostra **Raggiungibile fuori casa**, **Solo rete domestica**, **Connessione al relay...** oppure **Impossibile raggiungere
  il relay**.
- Funziona sulla porta web abituale, quindi la maggior parte delle reti aziendali lo consente.
- **Dispositivi aziendali:** i contenuti di lavoro finiranno sul tuo PC personale. Prima controlla le regole del tuo datore di lavoro.

### Chiave di accesso del relay

**Impostazioni > Altri dispositivi > Chiave di accesso del relay** (per impostazione predefinita: disattivata). Se è attiva, solo i dispositivi associati con la chiave presente nel codice di associazione possono raggiungere questo PC tramite il relay, così gli sconosciuti non possono occupare gli slot del relay destinati al tuo PC.

- Attivala **prima dell'associazione**. I dispositivi associati in precedenza devono associarsi di nuovo per usare il relay (la rete domestica continua a funzionare).
- **Nuova chiave** crea una chiave nuova dopo una conferma. Ogni dispositivo associato deve associarsi di nuovo per usare il relay; in casa non cambia nulla. Rimuovere un dispositivo non cambia la chiave, quindi usa **Nuova chiave** dopo aver rimosso un dispositivo di cui non ti fidi.
- Se il file della chiave non può essere usato, il relay resta disattivato invece di essere aperto, e la rete domestica continua a funzionare. Un file di chiave danneggiato viene messo da parte con un nome `.bad` e non viene mai sovrascritto.
- Se l'interruttore non resta attivo, il servizio di relay potrebbe aver bisogno di un aggiornamento dal suo lato. Disattiva di nuovo l'interruttore.

**Limiti:** il relay limita la velocità e la quantità di dati che un dispositivo può inviare, così un solo dispositivo non può intasare il servizio. Un uso normale è ben al di sotto di questi limiti.

---

## 14. Privacy e report di arresto anomalo

- **Nessuna analisi e nessun tracciamento dell'uso.** Solo un report di arresto anomalo può lasciare il tuo PC, e solo se lo lasci attivo.
- **Il tuo testo resta sui tuoi dispositivi.** Le domande e le risposte non vengono mai salvate né registrate dall'host. Nei log ci sono solo conteggi,
  tempi e stati.
- **I report di arresto anomalo sono attivi per impostazione predefinita e puoi disattivarli.** Se la finestra o l'host in background si blocca, un breve report
  ci aiuta a risolvere il problema. Puoi disattivarlo in qualsiasi momento in **Impostazioni > Privacy > Invia report di arresto anomalo**; l'effetto è immediato. La
  finestra di benvenuto ha la stessa opzione, attiva per impostazione predefinita, prima che venga inviato qualsiasi cosa.
  - **Inviato:** il tipo di errore e dove si è verificato (nomi di funzioni e moduli), le versioni dell'app e di Windows, se si tratta
    di una build dello Store e se proviene dalla finestra o dall'host.
  - **Non viene mai inviato:** domande o risposte, tutto ciò che digiti, nomi di file o percorsi delle cartelle, il nome del computer o dell'utente, quali app
    usano l'host e il tuo indirizzo IP. Il testo dell'errore viene scartato.
  - **Conservato per 90 giorni**, poi eliminato.
  - **Cosa viene inviato** (Impostazioni > Privacy) apre la pagina sulla privacy.
- **Tutto è crittato** quando lascia questo PC per un altro dei tuoi dispositivi.
- **Informativa sulla privacy:** Info > **Informativa sulla privacy**.
- Domande o richiesta di eliminare un report: mindthaapp@gmail.com.

[screenshot: Impostazioni > Privacy con l'interruttore del report di arresto anomalo]

---

## 15. Dove vengono salvati i tuoi dati, backup e rimozione

Tutto si trova nella cartella dei dati dell'app. **Info > Apri cartella dei dati** la apre.

| Cosa | Dove (nella cartella dei dati) | Backup? |
|---|---|---|
| Modelli scaricati | `models\`, oppure `Portal AI Host Models\` nella cartella che hai scelto in Impostazioni | Facoltativo. Possono essere scaricati di nuovo. Occupano molto spazio. |
| Impostazioni | `settings.json` | Sì |
| App autorizzate e relativi token | L'archivio app dell'host | Non trasferibile (protetto per il tuo utente Windows) |
| Dispositivi associati, limiti e statistiche di utilizzo | L'archivio dispositivi dell'host e un piccolo file di statistiche per ogni dispositivo | Non trasferibile |
| Associazione del portatile (modalità client) | `client\` | Non trasferibile. Associa di nuovo su un nuovo PC. |
| Log | `logs\` (a rotazione, con un limite di 10 MB) | No |
| File di discovery per le app | `discovery\host.json` | No |

**Backup:** chiudi Portal AI Host, poi copia la cartella dei dati. Impostazioni e modelli possono essere ripristinati copiandoli di nuovo. Le
autorizzazioni delle app, le associazioni dei dispositivi e i token sono protetti per il tuo utente Windows e per il tuo PC, quindi su un nuovo PC devi
autorizzare di nuovo le app e associare di nuovo i dispositivi.

**Rimozione:**
- *Un modello:* **Modelli > Rimuovi**. Vengono eliminati solo i file scaricati dall'host.
- *Residui:* **Modelli > Libera spazio**.
- *Un dispositivo:* **Dimentica** (Dispositivi su questo PC) oppure **Rimuovi** (Impostazioni).
- *L'accesso di un'app:* **Rimuovi accesso** (Dispositivi e app).
- *Tutto:* disinstalla l'app. Una cartella personalizzata per i modelli che hai scelto resta al suo posto; elimina tu la sua cartella `Portal AI Host Models`
  se vuoi che scompaia.

L'app non elimina mai nulla che non abbia creato lei, non sovrascrive mai i tuoi file e un modello che hai aggiunto tu viene rimosso solo come copia
dell'host (il tuo file originale resta intatto).

---

## HomeLab: i miei servizi di casa funzionano?

La scheda HomeLab è una bacheca di stato in sola lettura per i server e i dispositivi che usi a casa, come un media server o un NAS. Controlla solo se ciascuno di loro risponde. Non avvia, non arresta e non modifica nulla su di essi.

- **Aggiungi servizio** chiede un nome, un gruppo facoltativo, il tipo di controllo e l'indirizzo. Un controllo di una pagina web richiede un indirizzo http:// o https://. Un controllo di porta richiede una porta. Un controllo ping, se il ping è bloccato, passa al controllo della porta.
- Ogni scheda mostra un pallino e una parola (Attivo, Lento, Non risponde, In pausa, Non ancora controllato). Passa il mouse su una scheda per vedere il tempo di risposta e quando è stata attiva l'ultima volta. Premi Enter su una scheda per modificarla, Delete per eliminarla (te lo viene chiesto prima), Alt+Up e Alt+Down per spostarla.
- I servizi vengono controllati circa una volta al minuto, pochi alla volta, con un timeout di 5 secondi. Un servizio diventa "Non risponde" dopo due controlli falliti di seguito. Ricevi una notifica per ogni interruzione e i controlli restano in pausa mentre è in esecuzione un gioco o un'app a schermo intero.
- Per impostazione predefinita vengono accettati solo gli indirizzi della tua rete domestica. Per un indirizzo pubblico, spunta "Questo indirizzo è fuori da casa mia".
- L'elenco è salvato in homelab.json nella cartella dati dell'host. Non contiene mai password o token: un file che le contiene non viene letto e la scheda lo segnala.

## 16. Tasti di scelta rapida

| Tasti | Azione |
|---|---|
| Ctrl+1 | Home |
| Ctrl+2 | Modelli |
| Ctrl+3 | Dispositivi e app |
| Ctrl+4 | Dispositivi di questo PC |
| Ctrl+5 | Prova |
| Ctrl+, | Impostazioni |
| F1 | Info |
| Ctrl+Enter | Chiedi, in Prova |
| Esc | Chiudi Novità o una finestra di dialogo |

L'elenco si trova anche nel menu dell'app > **Tasti di scelta rapida**.

Aspetto: **Impostazioni > Aspetto** offre Tema (impostazione predefinita: quella di Windows), Materiale finestra (Mica), Angoli
(Arrotondati), Densità (Standard), Dimensione testo (Normale) e Animazioni (Segui Windows). Il contrasto elevato di Windows usa sempre
colori di sistema a tinta unita.

---

## 17. Risoluzione dei problemi e FAQ

**Il server dice di non essere in esecuzione.** Premi **Avvia Portal AI Host** in Home. Se non riesce a partire, riavvia il PC; se
non funziona, reinstallalo dal Microsoft Store.

**"Un altro utente di Windows su questo PC ha già Portal AI Host in esecuzione."** Chiedi a quell'utente di chiuderlo, oppure accedi con le sue credenziali.

**Le risposte sono lente.** Vedi la sezione 7. Un modello troppo grande per la memoria della tua scheda video lavora in parte sul processore.

**Un'app dice che l'AI non è disponibile.** Controlla che l'app sia autorizzata (Dispositivi e app), che non sia in pausa e che un modello sia
installato e non troppo grande per il PC.

**La prima risposta è lenta, le altre sono veloci.** Il modello era in riposo. Si carica alla prima richiesta. Scegli **Conserva il
modello caricato** in Impostazioni > Generali per evitarlo.

**I miei dati vengono inviati da qualche parte?** No. Le richieste e le risposte restano sui tuoi dispositivi. Solo i report di arresto anomalo possono uscire (sezione 14), e
puoi disattivarli.

**Posso usarlo senza internet?** Sì, una volta scaricato un modello.

**Costa qualcosa?** No.

**Quale modello dovrei scegliere?** Quello consigliato. Scegline uno più piccolo se il PC va lento, uno più grande se vuoi
risposte migliori e hai memoria a sufficienza.

**Il download si è bloccato su "Controllo del download"?** Aspetta. I file grandi richiedono un minuto per il controllo.

**L'abbinamento dice "troppi dispositivi".** Il limite è di 16 dispositivi. Rimuovine uno.

**Dov'è l'icona nell'area di notifica?** Fai clic sulla freccia vicino all'orologio per mostrare le icone nascoste.

Se il problema persiste, usa **Info > Copia versione**, poi scrivi a mindthaapp@gmail.com e incolla la versione nel
messaggio.

---

## 18. In arrivo

Queste funzioni sono previste, ma oggi non sono ancora nell'app.

- **Categorie di modelli nella pagina Modelli:** raggruppate per attività (chat e scrittura, programmazione, ragionamento, visione, embeddings, voce)
  con filtri e ricerca.
- **Scegliere quale modello risponde** e modelli che si chiedono aiuto a vicenda, in AI Portal.
- **Versione per macOS.**

---

## 19. Supporto

- **Feedback e idee:** Info > **Invia un feedback o suggerisci un'idea**.
- **Domande su supporto e privacy:** mindthaapp@gmail.com.
- **Versione:** la trovi in Info e **Copia versione** la mette negli appunti, pronta per il tuo messaggio.
- **Licenze:** Portal AI Host include llama.cpp (licenza MIT), che esegue i Modelli sul tuo PC. I Modelli vengono scaricati
  con le loro licenze (Apache 2.0 o MIT). Vedi Info.
