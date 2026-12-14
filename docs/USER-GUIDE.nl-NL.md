# Portal AI Host: gebruikershandleiding

Portal AI Host draait een AI-model op je pc en deelt het met je Portal-apps. Je vragen en bestanden blijven op je
eigen machines. Deze handleiding legt elk onderdeel van de app uit, wat de instellingen doen en wat je kunt doen als er iets misgaat.

Plekken waar een afbeelding hoort, zijn gemarkeerd met `[screenshot: ...]`.

## Wat de Store-versie bevat

- Download en voer chat- en tekstmodellen uit op je pc, met een geheugenbudget en een plaatsing (videokaart, geheugen of processor).
- Deel ze met Portal-apps op deze pc, met een machtigingsvraag voor elke app.
- Een HomeLab-tabblad dat controleert of je thuisservers en apparaten reageren, en een Apps-pagina voor de Portal-companion-apps.
- Koppel andere apparaten in je thuisnetwerk en gebruik de modellen van deze pc vanaf een laptop.
- Apparatenpagina: pauzeer een apparaat, dagelijkse limieten, stille uren, welke modellen elk apparaat mag gebruiken, gamingmodus.
- Twee modellen tegelijk voor een vertrouwd apparaat.
- Meldingen, crashrapporten (standaard aan, uit te schakelen) en je gegevens blijven op je eigen machines.

- Beelden en video's maken, MP4-output en clips samenvoegen, en video's opschalen, op Intel- en AMD-pc's (x64).
- Stemmen: spraak naar tekst, gesproken antwoorden en een nieuwe stem gemaakt van een korte opname, alleen als de spreker heeft ingestemd.
  Stemmen hebben een Intel- of AMD-pc (x64) nodig.
- De relay-toegangssleutel (sectie 13), nu de relayservice is bijgewerkt.

**Nog niet op Arm-pc's:** beelden en video's maken, videotools en stemmen. Chat- en modeldeling werken zoals op elke pc.
Geluid in MP4-video's gebruikt de audio-encoder die bij Windows hoort; als je pc die niet heeft, voeg dan de Windows Media
Feature Pack toe via Instellingen > Systeem > Optionele functies.

**Fotoboeken doorzoeken op betekenis:** apps die de Host gebruiken, kunnen hem vragen om afbeeldingen en woorden te beschrijven in één gedeelde ruimte, zodat je een fotoboek kunt doorzoeken op wat erop staat, in veel talen. Dit gebeurt alleen op deze pc en vereist een Intel- of AMD-pc (x64).

## Inhoudsopgave

1. [Snel aan de slag](#1-snel-aan-de-slag)
2. [Systeemvereisten, installeren, bijwerken, verwijderen](#2-systeemvereisten-installeren-bijwerken-verwijderen)
3. [Je oriënteren](#3-je-oriënteren)
4. [Modellen](#4-modellen)
5. [Apps en machtigingen](#5-apps-en-machtigingen)
6. [Uitproberen](#6-uitproberen)
7. [Prestatie-instellingen](#7-prestatie-instellingen)
8. [Meldingen](#8-meldingen)
9. [Andere apparaten AI op deze pc laten gebruiken](#9-andere-apparaten-ai-op-deze-pc-laten-gebruiken)
10. [Apparaten op deze pc](#10-apparaten-op-deze-pc)
11. [Modelbeheer en twee modellen tegelijk](#11-modelbeheer-en-twee-modellen-tegelijk)
12. [Je thuis-pc gebruiken vanaf een laptop (clientmodus)](#12-je-thuis-pc-gebruiken-vanaf-een-laptop-clientmodus)
13. [Buitenshuis: de relay en de toegangssleutel voor de relay](#13-buitenshuis-de-relay-en-de-toegangssleutel-voor-de-relay)
14. [Privacy en crashrapporten](#14-privacy-en-crashrapporten)
15. [Waar je gegevens worden opgeslagen, back-up en verwijderen](#15-waar-je-gegevens-worden-opgeslagen-back-up-en-verwijderen)
16. [Sneltoetsen](#16-sneltoetsen)
17. [Probleemoplossing en veelgestelde vragen](#17-probleemoplossing-en-veelgestelde-vragen)
18. [Later volgen](#18-later-volgen)
19. [Support](#19-support)

---

## 1. Snel aan de slag

1. Installeer Portal AI Host via de Microsoft Store en open het.
2. Het welkomstvenster controleert je pc (geheugen, videokaart, beschikbare schijfruimte) en adviseert één model. Kies
   **Starten met aanbevolen instellingen**, of **Downloaden** om zelf het model te kiezen. Met **Later kiezen** sla je dit over.
3. Zoek het pictogram in het systeemvak bij de klok. Portal AI Host wacht daar rustig. Klik erop voor een korte status.
4. Open **Uitproberen** en stel een korte vraag om te controleren of het model werkt.
5. De eerste keer dat een Portal-app AI wil gebruiken, vraagt een melding je of je dit toestaat of weigert.

[screenshot: het welkomstvenster met het aanbevolen model]

Op een laptop die in plaats daarvan de AI van je thuis-pc moet gebruiken, kies je **Mijn thuis-pc gebruiken** in het welkomstvenster. Zie
[sectie 12](#12-je-thuis-pc-gebruiken-vanaf-een-laptop-clientmodus).

**Gratis of betaald:** Portal AI Host is gratis. Voor geen enkele functie in deze handleiding heb je een account, aanmelding of aankoop nodig.

---

## 2. Systeemvereisten, installeren, bijwerken, verwijderen

### Vereisten

| | Minimum | Aanbevolen |
|---|---|---|
| Windows | Windows 11 (21H2, build 22000) of later, x64 of Arm64 | Hetzelfde |
| Geheugen | 8 GB | 16 GB of meer (32 GB of meer voor de grote modellen) |
| Grafische kaart | Geen (het model draait dan op de processor, wat langzamer is) | Een Vulkan-videokaart met 8 GB videogeheugen of meer (AMD, NVIDIA of Intel) |
| Vrije schijfruimte | 5 GB | 25 GB |

Elk model is 2 tot 20 GB. Op Arm64-pc's draait het model op de processor. Een internetverbinding is alleen nodig om
modellen te downloaden en voor de relay; zodra een model op je pc staat, werkt het offline.

### Installeren

Installere via de Microsoft Store. Meer is er niet nodig: geen Python, geen commandoregel, geen andere software. De AI-engine
zit in de app zelf.

### Starten met Windows

**Instellingen > Algemeen > Starten met Windows** (standaard: uit, behalve in het welkomstvenster met "Start met aanbevolen
instellingen", waar je hem aanzet). Als hij aanstaat, wacht Portal AI Host in het systeemvak nadat je bent ingelogd, zodat apps
hem meteen kunnen gebruiken.
- Meldt de schakelaar dat hij alleen in de geïnstalleerde app beschikbaar is, dan gebruik je een ontwikkelversie.
- Heb je hem uitgezet in Taakbeheer (Opstarttoepassingen), zet hem daar dan weer aan.
- Stelt je organisatie dit in, dan is de schakelaar vergrendeld.

### Bijwerken

De Store werkt de app bij. Na een update opent **Wat is er nieuw** een keer. Je kunt het later opnieuw openen via het appmenu.
Modellen blijven bij updates gewoon staan waar ze zijn.

### Verwijderen

Verwijder de app via **Instellingen van Windows > Apps**. Modellen in de standaardmap staan in de gegevens van de app zelf en
worden samen met de app verwijderd. Een eigen modellenmap die je zelf hebt gekozen, blijft onaangetast. Bekijk
[sectie 15](#15-waar-je-gegevens-worden-opgeslagen-back-up-en-verwijderen) vóór het verwijderen als je iets wilt bewaren.

---

## 3. Je oriënteren

Links staan deze pagina's opgesomd. Als het venster smal is, schuift de lijst weg achter de menuknop.

| Pagina | Waarvoor | Sneltoets |
|---|---|---|
| Start | Status, het actieve model, geheugengebruik, de app die nu AI gebruikt | Ctrl+1 |
| Modellen | Modellen downloaden, gebruiken en verwijderen. Twee tabbladen: **Modellen** en **Downloads** | Ctrl+2 |
| Apparaten en apps | Portal-apps toestaan of verwijderen, ze pauzeren, prioriteit instellen | Ctrl+3 |
| Apparaten van deze pc | De laptops en telefoons die met deze pc zijn gekoppeld (zie [sectie 10](#10-apparaten-op-deze-pc)) | Ctrl+4 |
| Uitproberen | Stel het model één korte vraag | Ctrl+5 |
| HomeLab | Lopen mijn thuisservers? (zie [HomeLab](#homelab-draaien-mijn-thuisdiensten)) | |
| Apps | Zoek en open de Portal-companion-apps die met de Host werken | |
| Instellingen | Alles wat je kunt instellen | Ctrl+, |
| Over | Versie, licenties en feedback | F1 |

In het appmenu vind je Instellingen, Sneltoetsen, Wat is er nieuw en Over.

**Tabblad Downloads.** Modellen die je downloadt, en voltooide of mislukte downloads, staan op het tabblad **Downloads** van de
pagina Modellen, zodat Start gefocust blijft op wat nu actief is. Een klein badgeje op het tabblad laat zien dat er iets bezig is.

**Pagina Apps.** Hier staan de Portal-companion-apps die op deze pc zijn geïnstalleerd, met een knop om elk apart te openen, en suggesties voor de
apps die je nog niet hebt. Met **Vernieuwen** controleer je opnieuw, en met **Genegeerde suggesties herstellen** krijg je suggesties terug die je hebt
weggeklapt.

**Instellingen** opent op een startpagina met live statuskaarten en een zoekvak, en daaronder een korte lijst met onderwerpen: AI van deze pc,
Snelheid en geheugen, Modellen en opslag, Andere apparaten, Uiterlijk en gevoel, Privacy, Werkt met en Toegang voor tools. Minder gebruikelijke
opties staan onder **Fijnafstemming**, en elk onderwerp heeft een knop **Standaardwaarden herstellen**. Oudere namen die in deze gids worden gebruikt,
horen bij deze onderwerpen: Prestaties valt onder Snelheid en geheugen, Weergave onder Uiterlijk en gevoel, en Algemeen, Meldingen en
Systeeminstellingen vind je via het zoekvak.

**Updatebalk.** In de Store-versie geeft een balk bovenaan aan wanneer de Microsoft Store een nieuwere versie heeft, met een knop die de Storepagina
opent. Sluit hem om hem te verbergen. De app zelf downloadt of installeert niets.

**Start** toont of de AI Gereed is, Bezig met antwoorden, Model wordt klaargemaakt, Rust (het model
wordt wakker zodra een app daarom vraagt) of dat er nog geen model is. **NU** toont welke app een antwoord
krijgt en ongeveer hoeveel woorden per seconde. Het toont ook hoeveel geheugen en videogeheugen het model
gebruikt, plus een knop **Nu laden** / **Nu uitladen**. **VANDAAG** telt de verzoeken van elke app. Een
gezondheidskaart meldt "Alles in orde" of somt op waar aandacht nodig is, elk met een oplossing met één
klik, zoals Model laden, Engine opnieuw starten, Bestanden controleren of Prestatie-instellingen openen.

[screenshot: Startpagina terwijl een app het model gebruikt]

Het pictuur in het systeemvak opent een klein pop-upvenster: model, geheugen, laatste verzoek en wachtrij,
met **App openen** en **Model uitladen**.

[screenshot: het pop-upvenster in het systeemvak]

Als het hostprogramma niet draait, biedt Start **Portal AI Host starten**. Als het meer dan één keer
onverwacht is afgesloten, meldt een balk **Veilige modus** dat het met voorzichtige instellingen is gestart.
Uw apps werken gewoon; start de pc opnieuw op als het blijft gebeuren.

---

## 4. Modellen

Een model is de AI die het werk doet. Bij **Modellen** (Ctrl+2) zie je welke je hebt en welke je kunt toevoegen.

### Aanbevolen model

Bij de eerste start en op de Start-pagina wordt "het beste model voor deze pc" aanbevolen, met een korte uitleg, gebaseerd op je geheugen,
het videogeheugen en de vrije schijfruimte. Wanneer er een beter model beschikbaar komt, verschijnt er een melding met de tekst **Er is een beter model beschikbaar**.
Je huidige model blijft gewoon staan totdat het nieuwe klaar is, en zelf bepaal je wanneer je het oude verwijdert.

### Een model downloaden

1. Open **Modellen**. Kies een model onder **Modellen die je kunt toevoegen**.
2. Druk op **Downloaden**. Een balk toont de voortgang en de resterende tijd.
3. Je kunt op elk moment **Pauzeren** en **Hervatten**. Met **Stoppen** gooi je het al gedownloade deel weg (na een bevestiging).
4. De host controleert de gedownloade bestanden voordat hij ze gebruikt.
5. Als het klaar is, druk je op **Dit model gebruiken**.

De voortgang van elke download zie je op het tabblad **Downloads** van de Modelpagina. Downloads kun je na een herstart hervatten en ze worden bestand voor bestand gecontroleerd. Een download heeft genoeg vrije schijfruimte nodig; als dat niet zo is,
toont de pagina hoeveel er ontbreekt en biedt hij **Map wijzigen in Instellingen** aan. De pc blijft wakker zolang een download loopt
(Instellingen > Prestaties, standaard aan).

[screenshot: Modelpagina met een download die bezig is]

Een model met de melding "Dit model is misschien te groot voor deze pc" kun je alsnog downloaden, maar hij kan traag werken of gewoon niet passen.

### Details, bestanden controleren, opnieuw downloaden, verwijderen

- **Details** toont waar het model goed voor is, waar je op moet letten, hoeveel geheugen het nodig heeft, de licentie, wanneer het voor het laatst
  is gebruikt en hoeveel ruimte het inneemt.
- Met **Bestanden controleren** controleer je een model op de schijf nog een keer. Er wordt nooit iets verwijderd. Een beschadigd model krijgt de melding **Beschadigd**.
- **Opnieuw downloaden** (bij een beschadigd model) verwijdert de beschadigde kopie en downloadt het opnieuw. Niets anders wordt gewist.
- Met **Verwijderen** haal je een model van deze pc, na een bevestiging waarin staat hoeveel ruimte je daarmee vrijmaakt. Als het model in gebruik is,
  laadt de host het eerst uit en vraagt hij welk model je hierna wilt gebruiken. Alleen bestanden die de host zelf heeft gedownload, worden verwijderd.

### Je eigen model toevoegen

Met **Model toevoegen** kun je een `.gguf`-bestand kiezen. De host maakt er zijn eigen kopie van in de modellenmap. Je origineel
wordt nooit gewijzigd of verplaatst. De regel krijgt de melding **Door jou toegevoegd**, en de host kan niet inschatten hoeveel geheugen het nodig heeft, dus
probeer het maar en zie hoe het werkt. **Verwijderen** bij zo'n model wist alleen de kopie van de host.

### Bestaande modellen op deze pc gebruiken (op locatie, alleen-lezen)

Portal AI Host kan ook `.gguf`-modellen ontdekken die je al in andere apps hebt staan, zonder ze te kopiëren:

- **Automatische controle bij opstarten:** een snelle controle op de achtergrond (maximaal 3 seconden) zoekt in bekende locaties naar Ollama, LM Studio,
  Hugging Face-cache, Jan, GPT4All, ComfyUI en alle mappen die je zelf hebt toegevoegd. Gevonden modellen krijgen een bronlabel (zoals
  **Van Ollama** of **Van LM Studio**).
- **Zoeken naar modellen:** op de pagina **Modellen** worden je schijven doorzocht op `.gguf`- en `.safetensors`-bestanden van minstens
  100 MB (maximaal 60 seconden, met een voortgangsbalk en knop **Annuleren**). Windows, Program Files, `$Recycle.Bin`, systeem-
  mappen en OneDrive-cloudplaceholders worden overgeslagen.
- **Map kiezen** en **Instellingen > Modellen > Andere modelmappen:** kies een map die op modellen wordt gecontroleerd, of bekijk en
  verwijder bewaakte mappen in Instellingen.
- **Alleen-lezen en op locatie:** gevonden bestanden worden nooit gekopieerd, verplaatst, hernoemd, gewijzigd of verwijderd. Niet ondersteunde
  formaten (zoals `.safetensors` of `.gguf`-bestanden die alleen voor diffusie dienen) worden grijs getoond met de reden in een tooltip. Als een bestand
  van schijf verdwijnt, wordt het gemarkeerd als **Ontbreekt**; met **Uit lijst verwijderen** vergeet je alleen het pad.
### LoRA's en Snel (Lightning)-presets

- **LoRA-filter:** kies op **Modellen** de filterchip **LoRA's** om LoRA-adapters te bekijken. Lokale LoRA-bestanden
  (`.safetensors`, `.ckpt`, `.pt`) die in je mappen `loras` worden gevonden (Host `<models>\loras` en ComfyUI `models\loras`) worden
  alleen-lezen en op locatie getoond, zonder de originele bestanden te kopiëren, verplaatsen of wijzigen.
- **Basismodelmatching:** elke LoRA legt de basismodellfamilie vast waarop hij gericht is (zoals `SDXL`, `Wan 2.1`, `Wan 2.2`
  of `Qwen-Image`). Taken voor afbeelding- en videogeneratie ondersteunen maximaal 8 LoRA's met sterkte `0.0`–`2.0` en blokkeren
  niet-pasende basismodelcombinaties met een foutmelding voordat de taak start.
- **Snel (Lightning)-preset:** ondersteunde afbeeldings- en videomodellen tonen een schakelaar **Snel (Lightning)** op **Modellen**, en
  afbeelding/video-taken accepteren `speed_preset: "fast_lightning"`. Met `speed_preset: "fast_lightning"` worden steps en CFG
  gezet op de gedocumenteerde waarden van de LoRA (4 steps, CFG 1.0, `euler`-sampler voor SDXL, Wan 2.1 en Wan 2.2; plus Qwen-Image
  in Personal-builds) en wordt de bijbehorende Lightning-LoRA gekoppeld wanneer die in je mappen `loras` wordt gevonden.
- **Store- versus Personal-licenties:** niet-commerciële catalogusitems en presets met een onduidelijke licentie (zoals Qwen-Image
  Lightning onder de Qwen Research License) zijn alleen beschikbaar in Personal-builds en uitgesloten van de Store-buildcatalogus
  en de Lightning-presets; lokaal gevonden LoRA-bestanden blijven alleen-lezen zichtbaar.

### Ruimte vrijmaken

**Ruimte vrijmaken** toont restjes die de app zelf heeft achtergelaten: onvoltooide downloads waar niets meer wordt hervat, oude kopieën die achterblijven nadat je
je modellen hebt verplaatst, en modellen die een controle als beschadigd heeft gemarkeerd. Je bevestigt voordat er iets wordt verwijderd. Modellen die je gebruikt en bestanden die je
zelf hebt toegevoegd, staan er nooit in. Onvoltooide downloads die je nog kunt hervatten, blijven een week bewaard.

### Modellenmap en het verplaatsen van je modellen

**Instellingen > Modellenmap** bepaalt waar nieuwe downloads terechtkomen. Laat het leeg om de standaardmap te gebruiken; typ een compleet pad zoals
`D:\Models` en druk op Enter. Al gedownloade modellen worden niet verplaatst of verwijderd. Ze blijven waar ze zijn en blijven in de lijst staan.
Wil je ze verplaatsen, accepteer dan **Mijn modellen daarheen verplaatsen**. Ze worden gekopieerd, gecontroleerd, en pas daarna worden de oude kopieën verwijderd. Het model
dat op dat moment in gebruik is, wordt gelost zolang dit loopt, en met **Verplaatsen annuleren** blijft alles waar het was.

### Geheugenbudget en balken

De balken **Geheugenbudget** op de pagina Modellen tonen het werkgeheugen en het videogeheugen: hoeveel de geladen modellen gebruiken, hoeveel er gereserveerd wordt
tijdens het laden van een model, en hoeveel er vrij is ten opzichte van je limieten (zie
[sectie 7](#7-prestatie-instellingen)). Een laadactie die over je geheugenlimiet heen zou gaan, wordt geweigerd met een duidelijke reden, voordat er iets wordt gestopt.

[screenshot: de balken Geheugenbudget met twee modellen geladen]

### Plaatsing: videokaart, geheugen of alleen processor

Waar een model draait, bepaal je via **Instellingen > Prestaties > Uitvoeren op** (Automatisch, Videokaart, Processor). Een model dat niet op de videokaart past,
draait deels op de processor (langzamer). Zie ook de plaatsing per model in
[sectie 11](#11-modelbeheer-en-twee-modellen-tegelijk), waarin **Alleen processor** zit.

### Limieten en gratis versus betaald

- Alle modellen in de lijst zijn gratis voor commercieel gebruik (Apache 2.0- of MIT-licenties); elk model toont zijn eigen licentie.
- Modellen worden gedownload van de pagina's van hun uitgevers op Hugging Face. De host accepteert alleen een vertrouwde, ondertekende modellijst.
  Als hij die lijst niet kan laden, verschijnt er een melding **Modellijst niet beschikbaar**; modellen die al op deze pc staan, blijven werken.

### Probleemoplossing

- *Er worden geen modellen getoond om te downloaden:* controleer je internetverbinding en druk op **Opnieuw proberen** op Start.
- *De download stopt:* druk op **Hervatten**; is er te weinig vrije ruimte, maak dan ruimte vrij of wijzig de map.
- *Model "is mogelijk te groot":* kies een kleiner model of verlaag de belasting in Instellingen > Prestaties.

---

## 5. Apps en machtigingen

Open **Apparaten en apps** (Ctrl+3).

- **Wacht op je antwoord:** een app die vroeg om de AI te gebruiken verschijnt hier en als een melding ("Voice Portal mag AI
  gebruiken op deze pc?"). Kies **Toestaan**, **Niet toestaan** of **Later beslissen**. De melding toont of de app een
  geverifieerde Portal-app is, een geïnstalleerde app die geen Portal-app is, of niet geverifieerd (vermeld dan waar vandaan
  hij draait; sta hem alleen toe als je hem zelf hebt gestart).
- **Apps die je AI-host mogen gebruiken:** elke toegestane app toont hoeveel verzoeken hij vandaag heeft gedaan en wanneer hij
  voor het laatst is gebruikt.
  - **Pauzeren** weigert nieuwe verzoeken totdat je hervat; de app houdt zijn toegang.
  - **Prioriteit** (Hoog, Normaal, Laag) bepaalt wie er als eerste aan bod komt als meerdere apps tegelijk iets vragen.
    Interactieve verzoeken gaan voor batchwerk, en een verzoek dat lang wacht schuift op, zodat een app met lage prioriteit
    nooit genegeerd wordt.
  - **Toegang intrekken** stopt de app totdat je hem weer toestaat. **Ongedaan maken** verschijnt dan even.

Apps moeten eerst vragen voordat ze de host mogen gebruiken. De host luistert alleen op deze pc, tenzij je delen met andere
apparaten inschakelt (paragraaf 9).

[screenshot: Pagina Apparaten en apps met één wachtende app en één toegestane app]

Ontwikkelaars: de host biedt een lokale, OpenAI-compatibele API op `http://127.0.0.1:41870` (chat completions met streaming,
embeddings, modellijst). Zie `api-v1.md`.

**Waar het wordt opgeslagen:** toegestane apps en hun tokens staan in de gegevensmap van de host, beveiligd voor je
Windows-gebruiker. Als je de toegang van een app intrekt, wordt het token verwijderd.

### Toegang voor tools

Met toegang voor tools kunnen een script, een editor of een commandoregelprogramma op deze pc de AI hier gebruiken zonder via
een app. Dit staat standaard uit. Open **Instellingen > Toegang voor tools**, schakel het in en kies **Token maken**. Controleer
de naam en de beperkingen (wat het token mag doen en, als je wilt, wanneer het stopt) en maak het daarna aan. Het token wordt
maar één keer getoond, dus kopieer het meteen naar de tool. Tokens werken alleen op deze pc, nooit vanaf andere apparaten.
**Intrekken** stopt de tool meteen; het token blijft in de lijst staan, maar is grijs.

### Werkt met

Werkt met laat deze app de modellen gebruiken van andere apps die al op deze pc draaien, zoals Ollama, LM Studio of Jan. Dit staat standaard uit. Open **Instellingen > Werkt met**, schakel **Apps gebruiken die ik al heb** in en kies **Opnieuw zoeken** om te zien welke van deze apps draait. Kies **Toevoegen** naast de apps die je wilt, of **Handmatig toevoegen** om een adres in te typen, zoals 127.0.0.1:8080. Deze apps werken via het adres dat ze op deze pc publiceren, en alleen adressen op deze pc worden geaccepteerd. Vraagt een app om een API-sleutel, plak die dan één keer: hij blijft op deze pc, beveiligd voor je Windows-account, en wordt nooit meer getoond. Bij elke app zie je of hij draait en hoeveel modellen hij heeft, en wat elk model kan wordt in woorden getoond; als een app dat niet zegt, staat er “Niet gemeld door deze app”, en je kunt de mogelijkheid zelf aanvinken als je weet dat het model die heeft. Open daarna **Apparaten en apps** en schakel **Modellen gebruiken van apps die u uitvoert, zoals Ollama** in voor elke app die je toestaat; dit staat standaard uit. Met **Verwijderen** verwijder je alleen de verbinding; er wordt niets gewist uit de andere app. Deze app is niet verbonden aan deze apps; hun namen worden alleen gebruikt om aan te geven welke apps hij kan gebruiken.

### Editors en chatapps (MCP), alleen in de persoonlijke build

De persoonlijke build bevat een klein programma, `portal-ai-host-mcp.exe`, waarmee editors en chatapps die MCP ondersteunen de modellen op deze pc kunnen gebruiken. Open **Instellingen > Toegang voor tools**. Kies in de kaart **Editors en chatapps (MCP)** voor **Token maken voor MCP** (die vinkt chat en embeddings aan, en dat vink je zelf aan voordat het token wordt gemaakt), kies daarna **Configuratie kopiëren** en plak de tekst in de MCP-instellingen van de app. Zet je token waar de tekst zegt “plak hier je tool-token”: de gekopieerde tekst bevat nooit een token. De kaart toont waar het programma staat; als het niet naast de app staat, hoort het bij de persoonlijke build. Het programma komt alleen tot deze pc, en **Intrekken** onder Toegang voor tools stopt het meteen.

---

## 6. Uitproberen

**Uitproberen** (Ctrl+4) controleert of het model werkt. Typ een korte vraag en druk op **Vragen** (of Ctrl+Enter). **Stoppen**
beeindigt het antwoord, **Wissen** maakt de pagina leeg. Er worden suggesties voor vragen aangeboden. Je ziet hoe lang de eerste
woorden op zich lieten wachten en de snelheid in tokens per seconde. Niets wat je hier typt wordt opgeslagen.

[screenshot: Uitproberen met een antwoord en de regel met de tijdsmeting]

---

## 7. Prestatie-instellingen

**Instellingen > Prestaties** zorgt ervoor dat de AI je pc niet vertraagt. Wijzigingen gelden direct; een model dat er niet meer in past wordt met de nieuwe limieten opnieuw geladen of niet geladen (het blijft op je schijf staan). Met **Standaardwaarden herstellen** zet je dit onderdeel terug.

| Instelling | Wat het doet | Standaard |
|---|---|---|
| Prestaties | Een voorinstelling: **Rustig** (ongeveer de helft van de snelheid, je pc blijft responsief), **Gebalanceerd** (goede snelheid, je eigen programma's gaan voor), **Snel** (snelste antwoorden, andere programma's kunnen trager worden), **Aangepast** | Gebalanceerd |
| Maximaal geheugen voor AI | De AI gebruikt nooit meer geheugen dan dit | 80% van het geheugen van je pc |
| Altijd vrij laten | Geheugen dat vrij blijft voor je andere programma's | Ingesteld via de voorinstelling |
| Uitvoeren op | **Automatisch** (videokaart wanneer dat helpt), **Videokaart** (snelst, mits het model erin past), **Processor** (trager, laat de videokaart vrij voor games) | Automatisch |
| Videogeheugen voor AI | Een bovengrens voor het videogeheugen dat de AI mag gebruiken | Ingesteld via de voorinstelling |
| Processorkernen | Minder kernen houden je pc responsief | Ingesteld via de voorinstelling |
| Prioriteit | **Laag** (je eigen werk eerst) of **Normaal** | Laag |
| Maximaal processorgebruik | Een plafond voor het processorgebruik | Geen limiet (100%) |
| Minderen wanneer | De AI draait met de laagste prioriteit en gebruikt maximaal de helft van je processor, en keert terug naar normaal als het voorbij is. Kies een van deze: er draait een game of een programma op volledig scherm, de pc werkt op batterij, een Portal-app is bezig met live werk zoals dicteren | Volledig schermprogramma, batterij en bezige app staan aan |

**Achtergrondplanning voor batches** (in het onderdeel Snelheid en geheugen) regelt het achtergrondwerk in de wachtrij: pauzeer het zolang je pc op batterij werkt, pauzeer het zolang een game of zware graphics-work draait, en voer het optioneel alleen 's nachts uit tussen tijden die je zelf kiest. Interactieve chat, dicteren en de apps die je gebruikt wachten daar nooit op. Beeld- en videotaken die draaiden toen de Host herstartte, worden daarna gewoon afgemaakt.

Onder **Geheugen vrijmaken bij inactiviteit** in **Instellingen > Algemeen** kies je **Model geladen houden**, **Na 5 minuten** of **Na 10 minuten** (standaard 10 minuten, 5 op batterij). Het model laadt weer zodra een app het vraagt. Geladen houden levert snellere antwoorden, maar gebruikt de hele tijd geheugen.

De teksten bij de schuifregelaars geven aan of het gekozen geheugen een model volledig op de videokaart laat passen, deels op de processor, of alleen op de processor, en bieden een kleiner model aan wanneer het huidige model er niet meer in past.

[screenshot: Instellingen > Prestaties]

**Problemen oplossen:** trage reacties op een pc met een videokaart betekenen meestal dat het model maar deels op de videokaart past. Kies dan een
kleiner model, of verhoog Videogeheugen voor AI. Als je pc tijdens gebruik haperingen vertoont, kies dan Rustig of verlaag Maximaal processorgebruik.

---

## 8. Meldingen

**Instellingen > Meldingen** regelt de korte Windows-berichten die verschijnen wanneer er iets van je vraagt en het venster dicht is. Ze
blijven stil zolang een full-screenprogramma op de voorgrond staat, en herhalen zich nooit vaker dan één keer om de paar minuten.

| Schakelaar | Betekenis |
|---|---|
| Een modeldownload is klaar of mislukt | Standaard aan |
| Een app vraagt om goedkeuring | Standaard aan |
| De AI-engine stopt of een controle mislukt | Standaard aan |
| Een apparaat koppelt of verbindt van buitenaf | Standaard aan (de meldingen uit [paragraaf 10](#10-apparaten-op-deze-pc)) |

Je kunt ze alle vier apart uitzetten. Met **Standaardwaarden herstellen** op dezelfde pagina zet je ze terug.

---

## 9. Andere apparaten AI op deze pc laten gebruiken

**Instellingen > Andere apparaten.** Standaard uit. Als je dit inschakelt, kan je eigen laptop of een andere pc in je
thuisnetwerk vragen om de AI van deze pc te gebruiken. Een apparaat moet eerst met een code worden gekoppeld, en elke app
erop heeft nog steeds jouw goedkeuring nodig.

### Een apparaat koppelen

1. Schakel **Andere apparaten AI op deze pc laten gebruiken** in. Windows kan vragen een netwerkrekel toe te staan.
2. Klik op **Een apparaat koppelen**. Er verschijnt een code en een QR-code, en met **Link kopiëren** kopieer je een koppellink.
3. Open op het andere apparaat de Portal-app (of Portal AI Host in clientmodus, [sectie 12](#12-je-thuis-pc-gebruiken-vanaf-een-laptop-clientmodus)), kies dat je verbinding wilt maken met een pc, en scan daarna de code, typ hem in of plak de link.
4. Hij controleert of hij met deze pc praat voordat er iets wordt verzonden, en toont daarna de naam van de pc en een vingerafdruk om dit te bevestigen.

De code werkt één keer, vijf minuten lang, voor één apparaat. Mislukte pogingen maken hem ongeldig; maak een nieuwe met
**Een apparaat koppelen**. **Koppelen annuleren** beëindigt hem.

[screenshot: de koppelcode en QR-code]

### Gekoppelde apparaten

Elk gekoppeld apparaat staat in de lijst met het tijdstip van laatst gebruik en een knop **Verwijderen**. Als je een
apparaat verwijdert, stopt de toegang meteen en eindigen ook de lopende verzoeken. Het apparaat moet opnieuw koppelen om
terug te komen. Er kunnen maximaal **16** apparaten worden gekoppeld.

### Andere instellingen op deze kaart

- **Ook buitenshuis bereikbaar** (de relay), zie [sectie 13](#13-buitenshuis-de-relay-en-de-toegangssleutel-voor-de-relay). Standaard: aan zodra andere apparaten zijn ingeschakeld.
- **Toegangssleutel voor relay**, zie sectie 13. Standaard: uit.
- **Apparaten mogen modellen vervangen**, zie [sectie 11](#11-modelbeheer-en-twee-modellen-tegelijk). Standaard: uit.

**Wat het netwerk over gaat:** verzoeken en antwoorden reizen versleuteld tussen je eigen apparaten. De verbinding in het
thuisnetwerk gebruikt een certificaat dat het apparaat tijdens het koppelen heeft vastgelegd. Niets gaat naar een server
van ons, behalve eventueel de blinde relay (sectie 13).

**Problemen oplossen:** *Een apparaat kan deze pc niet vinden:* controleer of beide op hetzelfde netwerk zitten, of deze pc
wakker is en of de host draait. *De code is "niet juist" of "op":* maak een nieuwe. *"Niet in je thuisnetwerk":* koppel
eerst een keer thuis.

---

## 10. Apparaten op deze pc

De pagina **Apparaten van deze pc** toont één kaart per gekoppelde laptop. Hier zie je wat elke laptop doet en kun je hem
beperken.

[screenshot: Apparaten op deze pc met twee apparaatkaarten]

### Wat een kaart toont

- Status (Online, Inactief, Offline), route (Thuisnetwerk of Relay (onderweg)) en wanneer hij voor het laatst is gezien.
- Wat hij nu draait, en waar hij op wacht.
- De verzoeken en tokens van vandaag, met een staafdiagram voor 7 dagen, per app.
- Het model dat in gebruik is, wie het heeft geladen, en de snelheid in tokens per seconde en de tijd tot het eerste byte.

### Knoppen

| Knop | Wat het doet |
|---|---|
| Pauzeren / Hervatten | Pauzeert het hele apparaat, of één van de apps. De laptop krijgt een duidelijk "gepauzeerd"-antwoord en gebruikt zijn eigen fallback, als je daar een hebt ingesteld. |
| Hernoemen | Verandert de naam die voor het apparaat wordt getoond |
| Limieten | Prioriteit, daglimieten, stille uren en toegestane modellen (hieronder) |
| Modelbeheer (schakelaar) | Zorgt dat dit apparaat modellen kan laden en lossen. Zie [paragraaf 11](#11-modelbeheer-en-twee-modellen-tegelijk) |
| Terugnemen | Losses het model dat dit apparaat heeft geladen. De keuze van deze pc komt weer gelden. Er wordt geen modelbestand aangeraakt. |
| Vergeten | Verwijdert het apparaat. De toegang stopt direct en de gebruiksgeschiedenis wordt gewist. Modellen blijven onaangeroerd. |

**Limieten** (onder de knop **Limieten** op de kaart, en daarna **Opslaan**):

- **Zelfde prioriteit als de apps van deze pc.** Uit (standaard): de apps van deze pc gaan voor. Aan: het apparaat wacht in dezelfde rij.
- **Verzoeken per dag** en **Tokens per dag.** Standaard: geen limiet. Als ze op zijn, krijgt het apparaat te horen dat het na
  middernacht op deze pc terugkomt.
- **Stille uren**, met **Van** en **Tot** (tijd van deze pc). Tussen die tijden krijgt het apparaat geen antwoorden. Standaard: uit.
- **Modellen die dit apparaat mag gebruiken.** Standaard: alle modellen.

### Gamemodus

Bovenaan de pagina. **Standaard: uit.** Als je dit aanzet, krijgen oproepen van andere apparaten te horen dat deze pc bezet is
zolang je speelt, zodat de games de videokaart houden. Deze pc telt als "gamen" wanneer Windows een full-screen game meldt, of
wanneer een ander programma de 3D-engine van de videokaart ongeveer 10 seconden lang voor 40% of meer bezighoudt, dus games in
een venster of een randloos venster tellen ook mee. Hij stopt met tellen ongeveer 30 seconden nadat de belasting stopt. Zijn de
grafische tellers niet beschikbaar op je pc, dan wordt alleen de full-screencontrole gebruikt. De laptop valt dan terug zoals
in zijn eigen instellingen is ingesteld.

### Meldingen

Er verschijnt een Windows-melding wanneer een nieuw apparaat koppelt, en wanneer een apparaat via de relay van buitenaf
verbindt. Zet ze uit met **Instellingen > Meldingen > Een apparaat koppelt of verbindt van buitenaf**.

### Gegevens

Gebruikscijfers zijn alleen aantallen (verzoeken en tokens per app per dag, 7 dagen bewaard). Er wordt geen prompt- of antwoorde tekst opgeslagen.
**Vergeten** verwijdert het gebruiksbestand van dat apparaat en niets anders.

---

## 11. Modelbeheer en twee modellen tegelijk

Standaard gebruikt een gekoppelte laptop het model dat deze pc geladen heeft. Je kunt een apparaat meer geven.

### Modelbeheer

**Instellingen > Andere apparaten**, op de rij van het apparaat: **Modelbeheer** (standaard: uit). Als je dit inschakelt, kan de laptop:
- geïnstalleerde modellen op deze pc laden en lossen,
- kiezen waar een model draait (Automatisch, Videokaart, Systeemgeheugen of Alleen processor),
- kiezen welk van de modellen van deze pc elke eigen app van het apparaat gebruikt.

Het kan nooit modellen downloaden, verwijderen, controleren of importeren, instellingen wijzigen of je bestanden aanraken, met of zonder deze
toestemming. Zet je dit uit, dan wordt het volgende verzoek van het apparaat geweigerd. Verwijder je het apparaat, dan vervalt de
toestemming, en opnieuw koppelen stelt hem niet terug.

De pc laat zien wie wat heeft geladen: "Geladen door <apparaat>: <model> (videokaart)". Met **Terugnemen** (op de kaart en in Instellingen)
los je het model dat een apparaat heeft geladen. De eigen keuze van deze pc komt terug en wordt geladen bij het volgende verzoek.

### Twee modellen tegelijk

Met Modelbeheer mag een laptop een tweede model op deze pc geladen houden, bijvoorbeeld één op de videokaart en één in het
systeemgeheugen.
- Jouw eigen model blijft in de eerste slot. Het model van een apparaat komt in de tweede slot, dus een apparaat duwt jouw model
  er nooit uit alleen om zijn eigen model te krijgen.
- Elke slot heeft een eigen wachtrij, zodat twee modellen tegelijk kunnen reageren. Een verzoek dat het tweede model noemt, gaat
  naar dat model; alles anders gaat naar jouw eigen model.
- Voordat het laadt, telt de host wat de andere slot al gebruikt op tegen je limieten. Een tweede model dat er niet in past, wordt
  geweigerd ("onvoldoende geheugen"). Er wordt niets stiekem gestopt.
- Jouw eigen keuzes winnen altijd. Als je een ander model kiest, er een lost, of jouw eigen model heeft het geheugen nodig, dan
  wordt het model van het apparaat gestopt en krijgt het apparaat dat te horen.
- Het tweede model van een apparaat blijft nooit eeuwig geladen; het wordt net als elk ander model gelost als het niet in gebruik is.
- **Alleen processor** voert een model uit zonder graphicslagen, met ongeveer de helft van de processor, bijvoorbeeld een hulpmodel op
  de processor terwijl een ander model de videokaart gebruikt.

[screenshot: Modellenpagina met twee modellen die door verschillende eigenaren zijn geladen]

### Apparaten mogen modellen vervangen

**Instellingen > Andere apparaten > Apparaten mogen modellen vervangen** (standaard: uit). Uit: een apparaat kan een model dat jouw
eigen apps gebruiken niet lossen. Aan: dat kan het, en je apps laden hun model opnieuw bij hun volgende verzoek. Bij twee apparaten
houdt het eerste dat laadt zijn model.

---

## 12. Je thuis-pc gebruiken vanaf een laptop (clientmodus)

Clientmodus zorgt ervoor dat Portal AI Host op een laptop de AI van een andere pc van je gebruikt, in plaats van zelf een model uit te voeren. Apps op de
laptop werken zoals eerder.

### Instellen

1. Zet op de thuis-pc **Andere apparaten AI op deze pc laten gebruiken** aan en druk op **Een apparaat koppelen** ([sectie 9](#9-andere-apparaten-ai-op-deze-pc-laten-gebruiken)). Druk op **Link kopiëren** en stuur de link naar de laptop.
2. Open op de laptop **Instellingen > Thuis-pc** (of kies **Mijn thuis-pc gebruiken** in het welkomstvenster).
3. Kies bij **Waar de AI draait** voor **Mijn thuis-pc gebruiken**. Er opent een venster **Mijn thuis-pc gebruiken**. Plak de link met **Link plakken**, druk op **Volgende**, controleer de pc-naam en de fingerprint en kies dan **Koppelen**. Geef de laptop een naam.
4. Op Start zie je nu de naam van de pc en een status: **Verbonden - thuisnetwerk**, **Verbonden - via relay**, **Verbinden...** of **Niet bereikbaar**.

[screenshot: het koppelvenster op de laptop]

### Instellingen (Instellingen > Thuis-pc)

| Instelling | Keuzes | Standaard |
|---|---|---|
| Waar de AI draait | Deze pc / Mijn thuis-pc gebruiken | Deze pc |
| Als de thuis-pc niet bereikbaar is | **Geen** (apps gebruiken hun eigen ingebouwde AI) / **Het model van deze laptop gebruiken** (laadt op verzoek) | Geen |
| Verbinding buitenshuis | **Automatisch** / **Handmatig** (dan geldt een **Relay gebruiken**-schakelaar alleen voor deze sessie en wordt hij teruggezet zodra de app sluit) | Automatisch |

- De eerste keer dat de thuis-pc niet bereikbaar is, wordt je één keer gevraagd wat je wilt doen; je kunt dit hier altijd later nog wijzigen.
- Met **Pc koppelen** koppel je opnieuw; **Ontkoppelen** vergeet de pc (modellen en downloads blijven zoals ze zijn); **Pc wijzigen** (op Start) opent deze instellingen; **AI hier draaien** (op Start) verlaat de clientmodus en houdt de koppeling opgeslagen.
- Als de thuis-pc Modelbeheer toestaat, verschijnt **Modellen op <pc-naam>** met knoppen voor laden, uitladen en plaatsen, plus **Pc-model per app**. Zonder die machtiging zegt de pagina: "Vraag de eigenaar van <pc-naam> om Modelbeheer in te schakelen voor deze laptop".
- Een laptop in clientmodus neemt geen verbindingen aan van andere apparaten en kan niet als tussenstap dienen naar je thuis-pc.

### Wat gebeurt er met de modellen van deze laptop

Bij het openen van de clientmodus wordt het geladen model van de laptop uitgeladen om geheugen vrij te maken. Modelbestanden, downloads en de modellenmap
blijven onaangetast. Bij het verlaten laadt het model weer zodra dat gevraagd wordt.

### Probleemoplossing

- **Niet bereikbaar:** controleer of de pc thuis aanstaat en in hetzelfde netwerk zit, of schakel de relay in.
- **"Deze laptop is van de pc verwijderd":** de pc thuis heeft hem verwijderd. Kies **Opnieuw koppelen**.
- **"De identiteit van <PC> is gewijzigd":** het certificaat van de pc komt niet meer overeen met wat de laptop heeft
  opgeslagen. Als je dit niet verwachtte, koppel dan niet opnieuw. Koppel anders ontkoppelen en koppel daarna opnieuw.
- **Koppelen op afstand lukt niet:** koppel eerst een keer thuis; de koppellink moet naar een adres in je thuisnetwerk wijzen.
- **Gepauzeerd, stille uren, een actief spel of een opgebruikte dagelijkse limiet:** de pc vertelt de laptop waarom; de laptop gebruikt dan zijn terugvaloptie.

**Waar het wordt opgeslagen:** de laptop bewaart zijn koppeling in de gegevensmap van de host, onder `client\`. De
apparaatsleutel en de tokens zijn beveiligd voor je Windows-gebruiker. **Ontkoppelen** verwijdert ze. Back-ups van deze map kun je niet terugzetten onder een andere Windows-gebruiker.

---

## 13. Buitenshuis: de relay en de toegangssleutel voor de relay

De relay zorgt ervoor dat een gekoppeld apparaat je pc overal bereikt. **Instellingen > Andere apparaten > Deze pc ook buitenshuis
bereikbaar maken.**

- Je pc maakt verbinding met een kleine relayservice. De relay geeft alleen versleutelde bytes door die zelf niet kan lezen en hij bewaart geen
  inhoud. Elk apparaat moet nog steeds gekoppeld zijn en tekent elk verzoek.
- De statusregel toont **Bereikbaar buitenshuis**, **Alleen thuisnetwerk**, **Verbinden met de relay...** of **Kan de relay niet
  bereiken**.
- Het werkt via de gebruikelijke webpoort, dus de meeste kantoornetwerken laten het toe.
- **Zaakapparaten:** werkcontent komt op je persoonlijke pc. Check eerst de regels van je werkgever.

### Toegangssleutel voor relay

**Instellingen > Andere apparaten > Toegangssleutel voor relay** (standaard: uit). Als deze aanstaat, kunnen alleen apparaten die met de sleutel in de koppelcode
zijn gekoppeld, deze pc via de relay bereiken. Zo kunnen onbekenden de relaysleuven voor je pc niet opmaken.

- Zet hem **aan vóór het koppelen**. Apparaten die eerder zijn gekoppeld, moeten opnieuw koppelen om de relay te gebruiken (het thuisnetwerk blijft werken).
- Met **Nieuwe sleutel** maak je na een bevestiging een nieuwe sleutel. Elk gekoppeld apparaat moet opnieuw koppelen om de relay te gebruiken; thuis verandert er niets. Het
  verwijderen van een apparaat verandert de sleutel niet, dus gebruik **Nieuwe sleutel** nadat je een apparaat hebt verwijderd dat je niet vertrouwt.
- Als het sleutelbestand niet kan worden gebruikt, blijft de relay uit in plaats van open, en het thuisnetwerk blijft werken. Een beschadigd sleutelbestand
  wordt onder een naam met `.bad` apart gezet en nooit overschreven.
- Als de schakelaar niet aan kan blijven, moet de relayservice mogelijk aan hun kant worden bijgewerkt. Zet de schakelaar dan weer uit.

**Limieten:** de relay beperkt hoe snel en hoeveel een apparaat kan versturen, zodat één apparaat de service niet kan overbelasten. Normaal gebruik blijft
ver onder deze limieten.

---

## 14. Privacy en crashrapporten

- **Geen analytics of gebruiksregistratie.** Alleen een crashrapport kan je pc verlaten, en alleen als je dat zelf aanzet.
- **Je tekst blijft op je machines.** Prompts en antwoorden worden nooit opgeslagen of gelogd door de host. Logs bevatten alleen aantallen,
  timing en statussen.
- **Crashrapporten staan standaard aan en je kunt ze uitzetten.** Als het venster of de host op de achtergrond crasht, helpt een kort rapport
  ons om het op te lossen. Zet het op elk moment uit via **Instellingen > Privacy > Crashrapporten versturen**; dan stopt het meteen. Het
  welkomstvenster heeft dezelfde keuze, standaard aangevinkt, voordat er iets wordt verstuurd.
  - **Verstuurd:** het type fout en waar het gebeurde (functie- en modulenames), de app- en Windows-versies, of het een Store-build is, en of het
    van het venster of van de host komt.
  - **Nooit verstuurd:** prompts of antwoorden, alles wat je typt, bestandsnamen of mappaden, je computernaam of gebruikersnaam, welke apps
    de host gebruiken, of je IP-adres. Fouttekst wordt weggegooid.
  - **90 dagen bewaard**, daarna verwijderd.
  - **Wat wordt verstuurd** (Instellingen > Privacy) opent de privacypagina.
- **Alles is versleuteld** zodra het deze pc verlaat voor een ander apparaat van je.
- **Privacybeleid:** Over > **Privacybeleid**.
- Vragen, of een verzoek om een rapport te verwijderen: mindthaapp@gmail.com.

[screenshot: Instellingen > Privacy met de schakelaar voor crashrapporten]

---

## 15. Waar je gegevens worden opgeslagen, back-up en verwijderen

Alles staat in de gegevensmap van de app zelf. **Over > Gegevensmap openen** opent die map.

| Wat | Waar (in de gegevensmap) | Back-up? |
|---|---|---|
| Gedownloade modellen | `models\`, of `Portal AI Host Models\` in de map die je bij Instellingen koos | Optioneel. Je kunt ze opnieuw downloaden. Ze zijn groot. |
| Instellingen | `settings.json` | Ja |
| Toegestane apps en hun tokens | De appopslag van de host | Niet overdraagbaar (beveiligd voor je Windows-gebruiker) |
| Gekoppelde apparaten, limieten, gebruiksstatistieken | De apparaatsopslag van de host en één klein statistiekbestand per apparaat | Niet overdraagbaar |
| Koppeling met een laptop (clientmodus) | `client\` | Niet overdraagbaar. Koppel opnieuw op een nieuwe pc. |
| Logboeken | `logs\` (rollend, max. 10 MB) | Nee |
| Discoveriebestand voor apps | `discovery\host.json` | Nee |

**Back-up maken:** sluit Portal AI Host en kopieer daarna de gegevensmap. Instellingen en modellen kun je terugzetten door ze terug te kopiëren. Appmachtigingen, apparaatkoppelingen en tokens zijn beveiligd voor je Windows-gebruiker en je pc, dus op een nieuwe pc moet je apps opnieuw toestaan en apparaten opnieuw koppelen.

**Verwijderen:**
- *Eén model:* **Modellen > Verwijderen**. Alleen bestanden die de host zelf heeft gedownload, worden verwijderd.
- *Restjes:* **Modellen > Ruimte vrijmaken**.
- *Een apparaat:* **Vergeten** (Apparaten op deze pc) of **Verwijderen** (Instellingen).
- *De toegang van een app:* **Toegang intrekken** (Apparaten en apps).
- *Alles:* verwijder de app. Een modelsmap die je zelf koos, blijft staan; verwijder de map `Portal AI Host Models` daarin zelf als je er vanaf wilt.

De app verwijdert nooit iets wat hij zelf niet heeft gemaakt, overschrijft je bestanden nooit, en een model dat je zelf hebt toegevoegd wordt alleen verwijderd als het de kopie van de host betreft (je originele bestand blijft onaangeroerd).

---

## HomeLab: draaien mijn thuisdiensten?

Het tabblad HomeLab is een statusoverzicht om alleen te lezen voor de servers en apparaten die je thuis draait, zoals een mediaserver of een NAS. Het controleert alleen of elk apparaat antwoordt. Het start, stopt of wijzigt niets op die apparaten.

- **Dienst toevoegen** vraagt om een naam, een optionele groep, het type controle en het adres. Een webpaginacontrole heeft een http://- of https://adres nodig. Een poortcontrole heeft een poort nodig. Een pingcontrole valt terug op de poort als ping geblokkeerd is.
- Elke kaart toont een stip en een woord (Online, Traag, Antwoordt niet, Gepauzeerd, Nog niet gecontroleerd). Beweeg je muis over een kaart, dan zie je de reactietijd en wanneer het apparaat voor het laatst online was. Druk op Enter op een kaart om hem te bewerken, op Delete om hem te verwijderen (je krijgt eerst een vraag), en gebruik Alt+Up en Alt+Down om hem te verplaatsen.
- Services worden ongeveer één keer per minute gecontroleerd, een paar tegelijk, met een time-out van 5 seconden. Een dienst krijgt de status "Antwoordt niet" na twee mislukte controles achter elkaar. Je krijgt één melding per storing, en de controles worden gepauzeerd zolang er een game of een fullscreen-app draait.
- Standaard worden alleen adressen op je thuisnetwerk geaccepteerd. Voor een openbaar adres vink je "Dit adres ligt buiten mijn huis" aan.
- De lijst staat in homelab.json in de gegevensmap van de host. Daarin staan nooit wachtwoorden of tokens; een bestand dat dat wel doet, wordt niet gelezen en het tabblad meldt dat.

## 16. Sneltoetsen

| Toetsen | Actie |
|---|---|
| Ctrl+1 | Start |
| Ctrl+2 | Modellen |
| Ctrl+3 | Apparaten en apps |
| Ctrl+4 | Apparaten van deze pc |
| Ctrl+5 | Uitproberen |
| Ctrl+, | Instellingen |
| F1 | Over |
| Ctrl+Enter | Vragen, bij Uitproberen |
| Esc | Sluit Wat is er nieuw of een dialoogvenster |

Deze lijst staat ook onder het appmenu > **Sneltoetsen**.

Weergave: **Instellingen > Weergave** biedt Thema (standaard: je Windows-instelling), Vensteroppervlak (Mica), Hoeken
(Afgerond), Dichtheid (Standaard), Tekstgrootte (Normaal) en Animaties (Volgen Windows). Het hoge contrast van Windows
gebruikt altijd effen systeemkleuren.

---

## 17. Probleemoplossing en veelgestelde vragen

**De host zegt dat hij niet draait.** Klik op **Portal AI Host starten** op Start. Lukt dat niet, herstart dan je pc;
lukt dat ook niet, installeer hem dan opnieuw via de Store.

**"Een andere Windows-gebruiker op deze pc draalt Portal AI Host al."** Vraag die gebruiker om hem af te sluiten, of log
in als die gebruiker.

**Antwoorden zijn traag.** Zie hoofdstuk 7. Een model dat te groot is voor je videogeheugen draelt deels op de processor.

**Een app zegt dat er geen AI beschikbaar is.** Controleer of de app is toegestaan (Apparaten en apps), niet is
gepauzeerd, en of er een model is geïnstalleerd dat niet te groot is voor je pc.

**Het eerste antwoord is traag, de volgende zijn snel.** Het model was aan het rusten. Hij laadt bij het eerste verzoek.
Kies **Het model geladen houden** in Instellingen > Algemeen om dat te voorkomen.

**Worden mijn gegevens ergens naartoe gestuurd?** Nee. Vragen en antwoorden blijven op je apparaten. Alleen
crashrapporten kunnen je verlaten (hoofdstuk 14), en die kun je uitzetten.

**Kan ik het gebruiken zonder internet?** Ja, zodra er een model is gedownload.

**Kost het iets?** Nee.

**Welk model moet ik kiezen?** Degene die wordt aanbevolen. Kies een kleiner model als je pc traag aanvoelt, en een
groter als je betere antwoorden wilt en genoeg geheugen hebt.

**Blijft de download hangen op "Controleren van de download"?** Wacht even. Grote bestanden even controleren duurt een
minuut.

**Bij het koppelen verschijnt "te veel apparaten".** De limiet is 16 apparaten. Verwijder er één.

**Waar is het pictogram in het systeemvak?** Klik op het pijltje bij de klok om verborgen pictogrammen te tonen.

Zit je er nog steeds niet uit? Gebruik dan **Over > Versie kopiëren** en stuur een mail naar
mindthaapp@gmail.com, met de versie in je bericht.

---

## 18. Later volgen

Dit staat gepland, maar zit er vandaag nog niet in de app.

- **Modelcategorieën op de pagina Modellen:** gegroepeerd per taak (chat en schrijven, coderen, redeneren, beeldbegrip, embeddings, spraak)
  met filters en zoekfunctie.
- **Kiezen welk model het antwoord geeft**, en modellen die elkaar om hulp vragen, in AI Portal.
- **macOS-versie.**

---

## 19. Support

- **Feedback en ideeën:** Over > **Feedback sturen of een idee voorstellen**.
- **Vragen over support en privacy:** mindthaapp@gmail.com.
- **Versie:** Over toont hem, en **Versie kopiëren** zet hem op je klembord voor je bericht.
- **Licenties:** Portal AI Host bevat llama.cpp (MIT-licentie), dat de modellen op je pc draait. De modellen worden
  gedownload onder hun eigen licenties (Apache 2.0 of MIT). Zie Over.
