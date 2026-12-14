# Portal AI Host: användarguide

Portal AI Host kör en AI-modell på din PC och delar den med dina Portal-appar. Dina frågor och filer stannar på dina
egna maskiner. Den här guiden förklarar alla delar av appen, vad inställningarna gör och vad du ska göra när något går fel.

Platser där en bild ska vara är markerade med `[screenshot: ...]`.

## Vad Store-versionen innehåller

- Ladda ner och kör chatt- och textmodeller på din PC, med en minnesbudget och placering (grafikkort, minne eller processor).
- Dela dem med Portalappar på den här PC:n, med en behörighetsfråga för varje app.
- En flik HomeLab som kontrollerar om dina hemmaservrar och enheter svarar, samt en Appar-sida för Portalens companion-appar.
- Parkoppla andra enheter på ditt hemanätverk och använda den här PC:ns modeller från en bärbar dator.
- Sidan Enheter: pausa en enhet, dagliga gränser, tysta timmar, vilka modeller varje enhet får använda, spelläge.
- Två modeller samtidigt för en betrodd enhet.
- Aviseringar, kraschrapporter (på som standard, går att stänga av) och att dina data stannar på dina egna maskiner.

- Bild- och videoproduktion, MP4-output och ihopfogning av klipp, samt videouppskalning, på Intel- och AMD-PC:er (x64).
- Röster: tal till text, talade svar och en ny röst skapad utifrån en kort inspelning, men bara när talaren har godkänt.
  Röster kräver en Intel- eller AMD-PC (x64).
- Reläåtkomstnyckeln (avsnitt 13), nu när relätjänsten är uppdaterad.

**Inte på Arm-PC:er än:** bild- och videoproduktion, videoverktyg och röster. Chatt och delning av modeller fungerar som på vilken PC som helst.
Ljud i MP4-videor använder ljudkodaren som följer med Windows; om din PC inte har den, lägg till Windows Media
Feature Pack under Inställningar > System > Tilläggsfunktioner.

**Söka i fotobibliotek efter betydelse:** appar som använder Host kan be den att beskriva bilder och ord i ett gemensamt utrymme, så att ett fotobibliotek går att söka efter vad som finns på bilderna, på många språk. Det här sker bara på den här PC:n och kräver en Intel- eller AMD-PC (x64).

## Innehåll

1. [Snabbstart](#1-snabbstart)
2. [Systemkrav, installera, uppdatera, avinstallera](#2-systemkrav-installera-uppdatera-avinstallera)
3. [Så hittar du dig](#3-så-hittar-du-dig)
4. [Modeller](#4-modeller)
5. [Appar och behörigheter](#5-appar-och-behörigheter)
6. [Testa](#6-testa)
7. [Inställningar för prestanda](#7-inställningar-för-prestanda)
8. [Aviseringar](#8-aviseringar)
9. [Låta andra enheter använda den här datorn](#9-låta-andra-enheter-använda-den-här-datorn)
10. [Enheter på den här datorn](#10-enheter-på-den-här-datorn)
11. [Modellstyrning och två modeller samtidigt](#11-modellstyrning-och-två-modeller-samtidigt)
12. [Använda hemdatorn från en bärbar dator (klientläge)](#12-använda-hemdatorn-från-en-bärbar-dator-klientläge)
13. [Utanför hemmet: reläet och åtkomstnyckeln för relä](#13-utanför-hemmet-reläet-och-åtkomstnyckeln-för-relä)
14. [Integritet och kraschrapporter](#14-integritet-och-kraschrapporter)
15. [Var datan lagras, säkerhetskopiering och borttagning](#15-var-datan-lagras-säkerhetskopiering-och-borttagning)
16. [Tangentbordsgenvägar](#16-tangentbordsgenvägar)
17. [Felsökning och vanliga frågor](#17-felsökning-och-vanliga-frågor)
18. [Kommer senare](#18-kommer-senare)
19. [Support](#19-support)

---

## 1. Snabbstart

1. Installera Portal AI Host från Microsoft Store och öppna det.
2. Välkomstfönstret kontrollerar din dator (minne, grafikkort, ledigt diskutrymme) och rekommenderar en modell. Välj
   **Starta med rekommenderade inställningar**, eller **Ladda ner** om du vill välja modellen själv. **Välj senare** hoppar över steget.
3. Leta efter ikonen i aktivitetsfältet nära klockan. Portal AI Host väntar där tyst. Klicka på den för en snabb status.
4. Öppna **Testa** och ställ en kort fråga för att kontrollera att modellen fungerar.
5. Första gången en Portal-app vill använda AI visas en dialogruta som frågar om du vill tillåta eller neka.

[screenshot: välkomstfönstret med den rekommenderade modellen]

På en bärbar dator som i stället ska använda hemdatorns AI väljer du **Använd min hemdator** i välkomstfönstret. Se
[avsnitt 12](#12-använda-hemdatorn-från-en-bärbar-dator-klientläge).

**Gratis eller betalt:** Portal AI Host är gratis. Du behöver inget konto, ingen inloggning och inget köp för någon av funktionerna i den här guiden.

---

## 2. Systemkrav, installera, uppdatera, avinstallera

### Krav

| | Minimum | Rekommenderat |
|---|---|---|
| Windows | Windows 11 (21H2, build 22000) eller senare, x64 eller Arm64 | Detsamma |
| Minne | 8 GB | 16 GB eller mer (32 GB eller mer för de stora modellerna) |
| Grafik | Ingen (modellen körs då på processorn, vilket är långsammare) | Ett Vulkan-grafikkort med 8 GB videominne eller mer (AMD, NVIDIA eller Intel) |
| Ledigt diskutrymme | 5 GB | 25 GB |

Modellerna är 2 till 20 GB var. Arm64-PC:er kör modellen på processorn. Du behöver en internetanslutning bara för att ladda ner
modellerna och för relät; när en modell ligger på din PC fungerar den offline.

### Installera

Installera från Microsoft Store. Inget annat behövs: varken Python, kommandorad eller annan programvara. AI-motorn är
en del av appen.

### Starta med Windows

**Inställningar > Allmänt > Starta med Windows** (standard: av, förutom i välkomstfönstret, där det slås på om du
väljer "Starta med rekommenderade inställningar"). När det är på väntar Portal AI Host i systemfältet efter att du har loggat in, så apparna kan använda det direkt.
- Om det står att växeln bara finns i den installerade appen kör du en utvecklingskopia.
- Om du slog av den i Aktivitetshanteraren (Startprogram), slå på den där igen.
- Om ditt företag har bestämt inställningen är växeln låst.

### Uppdatera

Butiken uppdaterar appen. Efter en uppdatering öppnas **Nyheter** en gång. Du kan öppna den igen från appmenyn.
Modellerna ligger kvar där de är även efter uppdateringar.

### Avinstallera

Ta bort appen i **Inställningar i Windows > Appar**. Modeller i standardmappen lagras inuti appens egna data och
tas bort tillsammans med den. En egen modellmapp som du har valt påverkas inte. Se
[avsnitt 15](#15-var-datan-lagras-säkerhetskopiering-och-borttagning) innan du avinstallerar om du vill behålla något.

---

## 3. Så hittar du dig

Vänster sida listar dessa sidor. När fönstret är smalt fälls listan ihop bakom menyknappen.

| Sida | Vad den är till för | Genväg |
|---|---|---|
| Start | Status, den aktiva modellen, minnesanvändning, appen som använder AI just nu | Ctrl+1 |
| Modeller | Ladda ner, använda och ta bort modeller. Två flikar: **Modeller** och **Hämtningar** | Ctrl+2 |
| Enheter och appar | Tillåt eller ta bort Portal-appar, pausa dem, ange prioritet | Ctrl+3 |
| Den här datorns enheter | Datorerna och telefonerna som är parade med den här datorn (se [avsnitt 10](#10-enheter-på-den-här-datorn)) | Ctrl+4 |
| Testa | Ställ en kort fråga till modellen | Ctrl+5 |
| HomeLab | Är mina hemmaservrar igång? (se [HomeLab](#homelab-är-mina-hemtjänster-uppe)) | |
| Appar | Hitta och öppna Portal-apparna som fungerar med Host | |
| Inställningar | Allt som går att ställa in | Ctrl+, |
| Om | Version, licenser och synpunkter | F1 |

Appmenyn innehåller Inställningar, Tangentbordsgenvägar, Nyheter och Om.

**Fliken Hämtningar.** Modeller du laddar ner, samt slutförda eller misslyckade nedladdningar, finns på fliken
**Hämtningar** på sidan Modeller, så att Start håller fokus på det som körs. En liten märkning på fliken visar när något pågår.

**Sidan Appar.** Här listas Portal-apparna som är installerade på den här datorn, med en knapp för att öppna var och en, och apparna
föreslås som du inte har ännu. **Uppdatera** söker igen, och **Återställ avvisade förslag** tar fram förslag som du
stängt.

**Inställningar** öppnas på en startsida med statuskort i realtid och ett sökfält, följt av en kort lista med ämnen: AI på den här datorn,
Hastighet och minne, Modeller och lagring, Andra enheter, Utseende och känsla, Integritet, Fungerar med och Verktygsåtkomst. Mindre vanliga
alternativ ligger under **Finjustering**, och varje ämne har en knapp för **Återställ standardvärden**. Äldre namn som används i den här guiden motsvarar
dessa ämnen: Prestanda finns under Hastighet och minne, Utseende finns under Utseende och känsla, och Allmänt, Aviseringar
och Systeminställningar hittar du med sökfältet.

**Uppdateringsfältet.** I Store-versionen berättar ett fält högst upp när Microsoft Store har en nyare version, med en
knapp som öppnar Store-sidan. Stäng det om du vill dölja det. Inget laddas ner eller installeras av appen själv.

**Start** visar om AI:n är Redo, Svarar, Förbereder modellen, Vilar (modellen vaknar när en app
frågar) eller ännu inte har någon modell. **JUST NU** visar vilken app som får ett svar och ungefär hur många ord per sekund. Den
visar också hur mycket minne och grafikminne som modellen använder, samt en **Ladda nu**-eller **Avlasta nu**-knapp. **IDAG** räknar
varje apps förfrågningar. Ett hälsokort säger "Allt är bra" eller listar vad som behöver uppmärksammas, med en åtgärd som du kör med ett klick
för varje, till exempel Ladda modellen, Starta om motorn, Kontrollera filer eller Öppna prestandainställningar.

[screenshot: Startsidan när en app använder modellen]

Ikonen i systemfältet öppnar en liten popup: modell, minne, senaste förfrågan och kö, med **Öppna appen** och **Avlasta modell**.

[screenshot: poppen i systemfältet]

Om värdprogrammet inte kör visar Start **Starta Portal AI Host**. Om det stängdes oväntat mer än en gång säger ett
fält för **Felsäkert läge** att det startade med försiktiga inställningar. Apparna fungerar fortfarande; starta om datorn om det händer igen.

---

## 4. Modeller

En modell är AI:n som gör jobbet. **Modeller** (Ctrl+2) visar vad du har och vad du kan lägga till.

### Rekommenderad modell

Vid första körningen och på startsidan föresslås "bästa modellen för den här PC:n" med ett enkelt skäl, baserat på ditt minne, grafikkortets minne och ledigt diskutrymme. När en bättre modell blir tillgänglig visas en meddelanderad med **En bättre modell finns**. Din nuvarande modell blir kvar tills den nya är klar, och du själv väljer när du ska ta bort den gamla.

### Ladda ner en modell

1. Öppna **Modeller**. Välj en modell under **Modeller du kan lägga till**.
2. Tryck på **Ladda ner**. En meddelanderad visar förlopp och återstående tid.
3. **Pausa** och **Återuppta** när som helst. **Stoppa** kastar bort den del som redan laddats ner (efter en bekräftelse).
4. Värdprogrammet kontrollerar de nedladdade filerna innan det använder dem.
5. När det är klart trycker du på **Använd den här modellen**.

Förloppet för varje nedladdning visas på fliken **Hämtningar** på sidan Modeller. Nedladdningar kan återupptas efter en omstart och kontrolleras fil för fil. En nedladdning kräver tillräckligt med ledigt diskutrymme; om så inte är fallet säger sidan hur mycket som saknas och erbjuder **Ändra mapp i Inställningar**. PC:n hålls vaken medan en nedladdning körs (Inställningar > Prestanda, på som standard).

[screenshot: Sidan Modeller med en pågående nedladdning]

En modell som är märkt "Den här kan vara för stor för den här PC:n" går fortfarande att ladda ner, men kan bli långsam eller inte få plats.

### Detaljer, kontrollera filer, hämta igen, ta bort

- **Detaljer** visar vad modellen är bra för, vad du bör tänka på, vilket minne den behöver, vilken licens den har, när den senast användes och hur mycket utrymme den tar.
- **Kontrollera filer** kontrollerar en modell på disken på nytt. Den tar aldrig bort något. En skadad modell märks **Skadad**.
- **Hämta igen** (för en skadad modell) tar bort den skadade kopian och laddar ner den igen. Inget annat tas bort.
- **Ta bort** tar bort en modell från den här PC:n efter en bekräftelse som säger hur mycket utrymme det frigör. Om modellen används lossar värdprogrammet den först och frågar vad som ska användas härnäst. Endast filer som värdprogrammet har laddat ner tas bort.

### Lägg till din egen modell

**Lägg till modell** gör att du kan välja en `.gguf`-fil. Värdprogrammet gör en egen kopia i mappen med modeller. Din originalfil ändras eller flyttas aldrig. Raden märks **Tillagd av dig**, och värdprogrammet kan inte uppskatta hur mycket minne den behöver, så prova den och se. **Ta bort** på en sådan modell tar bara bort värdprogrammets kopia.

### Använda befintliga modeller på den här PC:n (på plats, skrivskyddat)

Portal AI Host kan också hitta `.gguf`-modeller som du redan har i andra appar, utan att kopiera dem:

- **Automatisk kontroll vid start:** en snabb bakgrunds kontroll (upp till 3 sekunder) söker i kända platser efter Ollama, LM Studio,
  Hugging Face-cache, Jan, GPT4All, ComfyUI och alla mappar du har lagt till. Hittade modeller får en källbricka (till exempel
  **Från Ollama** eller **Från LM Studio**).
- **Sök efter modeller:** på sidan **Modeller** söker appen igenom dina diskar efter `.gguf`- och `.safetensors`-filer på minst
  100 MB (upp till 60 sekunder, med en förloppsindikator och en **Avbryt**-knapp). Windows, Program Files, `$Recycle.Bin`, systemmappar
  och molnplatshållare i OneDrive hoppas över.
- **Välj mapp** och **Inställningar > Modeller > Andra modellmappar:** välj en mapp som ska bevakas efter modeller, eller visa och
  ta bort bevakade mappar i Inställningar.
- **Skrivskyddad och på plats:** upptäckta filer kopieras, flyttas, döps om, ändras eller tas aldrig bort. Format som inte stöds
  (till exempel `.safetensors` eller `.gguf`-filer som bara fungerar för diffusion) visas gråade med orsaken i ett verktygstips. Om en fil
  försvinner från disken markeras den som **Saknas**; väljer du **Ta bort från listan** glömmer appen bara sökvägen.
### LoRA:er och förinställningar för Snabb (Lightning)

- **LoRA-filter:** På **Modeller** väljer du filterbrickan **LoRA:er** för att se LoRA-adaptere. Lokala LoRA-filer
  (`.safetensors`, `.ckpt`, `.pt`) som hittas i dina `loras`-mappar (Host `<models>\loras` och ComfyUI `models\loras`) visas
  som skrivskyddade på plats, utan att filerna kopieras, flyttas eller ändras.
- **Matchning av basmodell:** Varje LoRA registrerar vilken basmodellsserie den riktar sig mot (till exempel `SDXL`, `Wan 2.1`, `Wan 2.2`
  eller `Qwen-Image`). Jobb för bild- och videogenerering stöder upp till 8 LoRA:er med styrka `0.0`–`2.0` och blockerar
  icke matchande basmodellspar med ett fel innan körningen startar.
- **Förinställningen Snabb (Lightning):** Bild- och videomodeller som stöds visar en omkopplare för **Snabb (Lightning)** på **Modeller**, och
  jobb för bild/video accepterar `speed_preset: "fast_lightning"`. Att använda `speed_preset: "fast_lightning"` ställer in steg och CFG
  till LoRA:ens dokumenterade värden (4 steg, CFG 1.0, `euler`-sampler för SDXL, Wan 2.1 och Wan 2.2; plus Qwen-Image
  i Personal-versioner) och bifogar den matchande Lightning LoRA:n om den hittas i dina `loras`-mappar.
- **Butiks- och Personal-licenser:** Icke-kommersiella katalogposter och förinställningar med oklar licens (till exempel Qwen-Image
  Lightning under Qwen Research License) finns bara i Personal-versioner och är uteslutna ur katalogen och Lightning-förinställningarna i Store-versionen;
  lokalt upptäckta LoRA-filer förblir synliga som skrivskyddade.

### Frigör utrymme

**Frigör utrymme** listar rester som appen själv har skapat: ofullbordade nedladdningar som inget återupptar, gamla
kopior som blev kvar när du flyttade dina modeller, och modeller som en kontroll hittade vara skadade. Du bekräftar innan
något tas bort. Modeller du använder och filer du själv har lagt till listas aldrig. Avbrutna nedladdningar som du
fortfarande kan återuppta behålls i en vecka.

### Mapp för modeller och flytta dina modeller

**Inställningar > Mapp för modeller** anger var nya nedladdningar hamnar. Lämna den tom för att använda standardmappen;
skriv en fullständig sökväg till exempel `D:\Models` och tryck Enter. Redan nedladdade modeller flyttas eller tas inte
bort. De stannar där de är och förblir listade. Vill du flytta dem godkänner du **Flytta mina modeller dit**. De
kopieras, kontrolleras och först därefter tas de gamla kopiorna bort. Modellen som används avladdas under tiden detta
pågår, och **Avbryt flytten** lämnar allt där det var.

### Minnesbudget och staplar

Staplarna för **Minnesbudget** på sidan Modeller visar RAM och grafikkortets minne: hur mycket de inlästa modellerna
använder, hur mycket som reserveras under tiden en modell läses in, och hur mycket som är ledigt mot dina gränser (se
[avsnitt 7](#7-inställningar-för-prestanda)). En inläsning som skulle överskrida din minnesgräns nekas med ett tydligt skäl
innan något stoppas.

[screenshot: staplarna för Minnesbudget med två inlästa modeller]

### Placering: grafikkort, minne eller endast processor

Var en modell körs bestäms av **Inställningar > Prestanda > Kör på** (Automatisk, Grafikkort, Processor). En modell som
inte får plats på grafikkortet körs delvis på processorn (långsammare). Se också placeringen per modell i
[avsnitt 11](#11-modellstyrning-och-två-modeller-samtidigt), som innehåller **Endast processor**.

### Gränser och gratis mot betalt

- Alla modeller i listan är gratis att använda kommersiellt (Apache 2.0- eller MIT-licens); varje modell visar sin egen
  licens.
- Modellerna laddas ner från sina utgivares sidor på Hugging Face. Värden accepterar bara en pålitlig, signerad
  modellista. Om den inte kan läsa in listan visas **Modelllistan är inte tillgänglig** i ett fält; modeller som redan
  finns på den här datorn fungerar fortfarande.

### Felsökning

- *Inga modeller listas att ladda ner:* kontrollera anslutningen till internet och tryck på **Försök igen** på Start.
- *Nedladdningen stannar:* tryck på **Återuppta**; om det lediga utrymmet är litet, frigör utrymme eller byt mapp.
- *Modellen "kan vara för stor":* välj en mindre, eller sänk belastningen i Inställningar > Prestanda.

---

## 5. Appar och behörigheter

Öppna **Enheter och appar** (Ctrl+3).

- **Väntar på ditt svar:** en app som bett om att få använda AI:n visas här och som en fråga ("Låt Voice Portal använda AI på den här
  PC:n?"). Välj **Tillåt**, **Tillåt inte** eller **Bestäm senare**. Frågan visar om appen är en Verifierad Portal-app,
  en installerad app som inte är en Portal-app, eller om den inte är verifierad (i så fall anges var den körs från; tillåt den bara om du
  själv startade den).
- **Appar som kan använda din AI-värd:** varje app du har tillåtit visar förfrågningar idag och när den senast användes.
  - **Pausa** nekar nya förfrågningar tills du återupptar; appen behåller sin åtkomst.
  - **Prioritet** (Hög, Normal, Låg) avgör vem som går före när flera appar frågar samtidigt. Interaktiva förfrågningar går
    före batcharbete, och en förfrågan som väntar länge flyttas upp så att en app med låg prioritet aldrig blir hungrig.
  - **Ta bort åtkomst** stoppar appen tills du tillåter den igen. **Ångra** visas en stund.

Appar måste fråga innan de får använda värden. Värden lyssnar bara på den här PC:n om du inte slår på delning med andra enheter
(avsnitt 9).

[screenshot: Sidan Enheter och appar med en app som väntar och en app som är tillåten]

Utvecklare: värden erbjuder ett OpenAI-kompatibelt lokalt API på `http://127.0.0.1:41870` (chat completions med streaming,
embeddings, modellista). Se `api-v1.md`.

**Var den lagras:** tillåtna appar och deras tokens finns i värdenas datafolder, skyddade för din Windows-användare.
Om du tar bort en apps åtkomst tas även dess token bort.

### Verktygsåtkomst

Verktygsåtkomst gör att ett skript, en editor eller ett kommandoralsprogram på den här PC:n kan använda AI:n här utan att gå
igenom en app. Det är avstängt som standard. Öppna **Inställningar > Verktygsåtkomst**, slå på det och välj **Skapa token**.
Kontrollera namnet och begränsningarna (vad token får göra och, om du vill, när den slutar fungera), och skapa den sedan. Token
visas bara en gång, så kopiera in den i verktyget. Tokens fungerar bara på den här PC:n, aldrig från andra enheter. **Återkalla**
stoppar verktyget direkt; token ligger kvar i listan, nedtonad.

### Fungerar med

Works with gör att den här appen kan använda modellerna från andra appar som redan kör på den här datorn, till exempel Ollama, LM Studio eller Jan. Den är avstängd som standard. Öppna **Inställningar > Fungerar med**, aktivera **Använd appar jag redan har** och välj **Sök igen** för att se vilka av dessa appar som körs. Välj **Lägg till** bredvid de du vill ha, eller **Lägg till manuellt** om du vill skriva in en adress som 127.0.0.1:8080. Dessa appar fungerar via den adress de publicerar på den här datorn, och bara adresser på den här datorn accepteras. Om en app begär en API-nyckel klistrar in du den en gång: den stannar på den här datorn, skyddad för ditt Windows-konto, och visas aldrig igen. Varje app visar om den körs och hur många modeller den har, och vad varje modell kan göra visas i text; när en app inte säger något visas “Rapporteras inte av den här appen”, och du kan bocka för förmågan själv om du vet att modellen har den. Öppna sedan **Enheter och appar** och aktivera **Använd modeller från appar du kör, till exempel Ollama** för varje app du tillåter; den är avstängd som standard. **Ta bort** tar bara bort anslutningen, och inget raderas från den andra appen. Den här appen är inte anknuten till dessa appar; deras namn används bara för att säga vilka appar den kan använda.

### Redigerare och chattappar (MCP), endast personlig version

Den personliga versionen innehåller ett litet program, `portal-ai-host-mcp.exe`, som gör att redigerare och chattappar som stöder MCP kan använda modellerna på den här datorn. Öppna **Inställningar > Verktygsåtkomst**. I kortet **Redigerare och chattappar (MCP)**, välj **Skapa token för MCP** (den bockar för chatt och embeddings, och du kontrollerar det innan token skapas), välj sedan **Kopiera konfiguration** och klistra in texten i appens MCP-inställningar. Placera din token där texten säger “klistra in din verktygstoken här”: den kopierade texten innehåller aldrig någon token. Kortet visar var programmet finns; när det inte ligger bredvid appen följer det med den personliga versionen. Programmet når bara den här datorn, och **Återkalla** under Verktygsåtkomst stoppar det direkt.

---

## 6. Testa

**Testa** (Ctrl+4) kontrollerar att modellen fungerar. Skriv en kort fråga och tryck på **Fråga** (eller Ctrl+Enter). **Stoppa**
avslutar svaret, och **Rensa** tömmer sidan. Du får också förslag på frågor att välja mellan. Den visar hur lång tid de första
orden tog och hastigheten i token per sekund. Inget du skriver här sparas.

[screenshot: Testa med ett svar och raden med tidsåtgång]

---

## 7. Inställningar för prestanda

**Inställningar > Prestanda** gör så att AI:n inte saktar ned din PC. Ändringarna gäller direkt; en modell som inte längre
får plats laddas om med de nya gränserna eller avlastas (den ligger kvar på disken). **Återställ till standard** återställer
avsnittet.

| Inställning | Vad den gör | Standard |
|---|---|---|
| Prestanda | En förinställning: **Tyst** (ungefär halva hastigheten, PC:n förblir responsiv), **Balanserad** (bra hastighet, dina program går före), **Snabb** (snabbast svar, andra program kan bli långsammare), **Anpassad** | Balanserad |
| Största minne för AI | AI:n använder aldrig mer minne än så här | 80 % av PC:ns minne |
| Lämna alltid ledigt | Minne som hålls ledigt för dina andra program | Bestäms av förinställningen |
| Kör på | **Automatisk** (grafikkort när det hjälper), **Grafikkort** (snabbast, om modellen får plats), **Processor** (långsammare, lämnar grafikkortet ledigt till spel) | Automatisk |
| Grafikminne för AI | En takgräns för hur mycket grafikminne AI:n får använda | Bestäms av förinställningen |
| Processorkärnor | Färre kärnor håller din PC responsiv | Bestäms av förinställningen |
| Prioritet | **Låg** (ditt eget arbete först) eller **Normal** | Låg |
| Högsta processoranvändning | En takgräns för processoranvändning | Ingen gräns (100 %) |
| Dämpa när | AI:n kör med lägsta prioritet och använder högst halva processorn, och går tillbaka till normalt när det är slut. Välj något av: ett spel eller fullskärmsprogram körs, PC:n är på batteri, en Portal-app är upptagen med arbete i realtid, som till exempel diktering | Fullskärmsprogram, batteri och upptagen app är på |

**Bakgrundsschemaläggning för batchar** (under ämnet Hastighet och minne) styr köade bakgrundsjobb: pausa dem medan PC:n är
på batteri, pausa dem medan ett spel eller ett tungt grafikarbete körs, och vid behov köra dem bara på natten mellan tider du
väljer. Interaktiv chatt, diktering och apparna du använder väntar aldrig på dem. Bild- och videojobb som kördes när Host
startade om fortsätter efteråt.

Under **Frigör minne när den är inaktiv** i **Inställningar > Allmänt** väljer du **Behåll modellen laddad**, **Efter 5
minuter** eller **Efter 10 minuter** (standard är 10 minuter, 5 på batteri). Modellen laddas in igen nästa gång en app
frågar. Att behålla den laddad ger snabbare svar men använder minne hela tiden.

Slidernas tips säger om det valda minnet räcker för att få en modell helt på grafikkortet, delvis på processorn eller bara på
processorn, och föreslår en mindre modell när den nuvarande inte längre får plats.

[screenshot: Inställningar > Prestanda]

**Felsökning:** långa svar på en PC med grafikkort betyder vanligtvis att modellen bara delvis får plats på grafikkortet. Välj en mindre modell, eller öka Grafikminne för AI. Om din PC hakar upp sig medan du använder den, välj Tyst eller sänk Högsta processoranvändning.

---

## 8. Aviseringar

**Inställningar > Aviseringar** styr korta Windows-meddelanden som visas när något behöver dig och fönstret är stängt. De
är tysta när ett helskärmsprogram ligger överst, och upprepas aldrig oftare än en gång vart par minut.

| Brytare | Betydelse |
|---|---|
| En modellhämtning slutförs eller misslyckas | På som standard |
| En app begär godkännande | På som standard |
| AI-motorn stoppar eller en kontroll misslyckas | På som standard |
| Meddela när en enhet kopplas eller ansluter utifrån | På som standard (aviseringarna i [avsnitt 10](#10-enheter-på-den-här-datorn)) |

Du kan stänga av varje avisering för sig. **Återställ till standard** på samma sida sätter tillbaka dem.

---

## 9. Låta andra enheter använda den här datorn

**Inställningar > Andra enheter.** Av som standard. När det är på kan din egen laptop eller en annan dator i
hemmanätverket begära att få använda den här datorns AI. En enhet måste först parkopplas med en kod, och varje app på den
behöver fortfarande ditt godkännande.

### Koppla en enhet

1. Slå på **Låt andra enheter använda AI på den här datorn**. Windows kan fråga om du vill tillåta en nätverksregel.
2. Tryck på **Koppla en enhet**. En kod och en QR-kod visas, och **Kopiera länk** kopierar en parkopplingslänk.
3. På den andra enheten, öppna Portal-appen (eller Portal AI Host i clientläge, [avsnitt 12](#12-använda-hemdatorn-från-en-bärbar-dator-klientläge)), välj att ansluta till en dator, skanna sedan koden, skriv in den eller klistra in länken.
4. Den kontrollerar att den pratar med den här datorn innan något skickas, och visar sedan datorns namn och ett fingeravtryck så att du kan bekräfta.

Koden fungerar en gång, i 5 minuter, för en enhet. Felaktiga försök förbrukar den; skapa en ny med **Koppla en enhet**.
**Avbryt parkoppling** avslutar den.

[screenshot: parkopplingskoden och QR-koden]

### Kopplade enheter

Varje parkopplad enhet listas med tiden för senast användning och en **Ta bort**-knapp. Att ta bort en enhet stoppar
åtkomsten direkt, och pågående förfrågningar avbryts. Den måste parkopplas igen för att komma tillbaka. Högst **16**
enheter kan parkopplas.

### Övriga inställningar på det här kortet

- **Nå även den här datorn utanför hemmet** (relät), se [avsnitt 13](#13-utanför-hemmet-reläet-och-åtkomstnyckeln-för-relä). Standard: på så snart andra enheter är aktiverade.
- **Åtkomstnyckel för relä**, se avsnitt 13. Standard: av.
- **Enheter får ersätta modeller**, se [avsnitt 11](#11-modellstyrning-och-två-modeller-samtidigt). Standard: av.

**Vad som passerar nätverket:** förfrågningar och svar färdas krypterat mellan dina egna enheter. Anslutningen till
hemmanätverket använder ett certifikat som enheten sparade när den parkopplades. Inget går till någon av våra servrar,
förutom om du vill det blindade relät (avsnitt 13).

**Felsökning:** *En enhet hittar inte den här datorn:* kontrollera att båda ligger på samma nätverk, att den här datorn
inte somnar och att värden körs. *Koden är "inte rätt" eller "har tagit slut":* skapa en ny. *"Inte på ditt
hemmanätverk":* parkoppla en gång hemma först.

---

## 10. Enheter på den här datorn

Sidan **Den här datorns enheter** visar ett kort per parade bärbar dator. Det är här du ser vad varje bärbar dator
gör och begränsar den.

[screenshot: Enheter på den här datorn med två enhetskort]

### Vad ett kort visar

- Status (Online, Vilande, Offline), väg (Hemmanätverk eller Relä (borta)) och när den senast sågs.
- Vad den kör just nu och vad som väntar.
- Dagens förfrågningar och tokens, med ett stapeldiagram för 7 dagar, per app.
- Modellen som används, vem som laddade den, samt hastighet i tokens per sekund och tid till första byten.

### Kontroller

| Kontroll | Vad den gör |
|---|---|
| Pausa / Återuppta | Pausar hela enheten eller en av dess appar. Den bärbara datorn får ett tydligt "pausat" svar och använder sin egen reservlösning, om du har ställt in en. |
| Byt namn | Ändrar namnet som visas för enheten |
| Gränser | Prioritet, dagliga gränser, tysta timmar och tillåtna modeller (nedan) |
| Modellstyrning (omkopplare) | Låter den här enheten ladda och avladda modeller. Se [avsnitt 11](#11-modellstyrning-och-två-modeller-samtidigt) |
| Ta tillbaka | Laddar ur modellen som den här enheten laddade. Den här datorns eget val kommer tillbaka. Ingen modellfil rörs. |
| Glöm | Tar bort enheten. Åtkomsten stoppas direkt och användningshistoriken raderas. Modeller rörs inte. |

**Gränser** (under kortets **Gränser**-knapp, sedan **Spara**):

- **Samma prioritet som den här datorns appar.** Av (standard): den här datorns egna appar går före. På: enheten väntar i samma kö.
- **Förfrågningar per dag** och **Tokens per dag.** Standard: ingen gräns. När de är slut sägs enheten att komma tillbaka
  efter midnatt på den här datorn.
- **Tysta timmar**, med **Från** och **Till** (den här datorns tid). Enheten får inga svar under dessa tider. Standard: av.
- **Modeller som den här enheten får använda.** Standard: alla modeller.

### Spelläge

Längst upp på sidan. **Standard: av.** När det är på får anrop från andra enheter veta att den här datorn är upptagen
medan du spelar, så att spelen behåller grafikkortet. Den här datorn räknas som "spelläge" när Windows rapporterar ett
helskärmspel, eller när ett annat program håller grafikkortets 3D-motor upptagen på 40 % eller mer i cirka 10 sekunder,
så spel i ett fönster eller i ett kantlöst fönster räknas också. Räkningen stoppas cirka 30 sekunder efter att
belastningen upphör. Om grafikkontrollerna inte är tillgängliga på din dator används bara helskärmskontrollen. Den
bärbara datorn använder då sin reservlösning enligt det som är inställt i sina egna inställningar.

### Aviseringar

En Windows-avisering visas när en ny enhet paras och när en enhet ansluter via reläet utifrån. Stäng av dem med
**Inställningar > Aviseringar > Meddela när en enhet kopplas eller ansluter utifrån**.

### Data

Användningsiffrorna är bara antal (förfrågningar och tokens per app per dag, sparas i 7 dagar). Ingen prompt- eller svarstext lagras.
**Glöm** tar bort den enhetens användningsfil och inget annat.

## 11. Modellstyrning och två modeller samtidigt

Som standard använder en parade bärbar dator vilken modell som helst som den här datorn har läst in. Du kan ge en enhet mer.

### Modellstyrning

**Inställningar > Andra enheter**, på enhetens rad: **Modellstyrning** (standard: Av). Med den på kan datorn:
- läsa in och läsa ut installerade modeller på den här datorn,
- välja var en modell körs (Automatisk, Grafikkort, Systemminne eller Endast processor),
- välja vilken av den här datorns modeller var och en av sina egna appar använder.

Den kan aldrig ladda ner, ta bort, kontrollera eller importera modeller, ändra inställningar eller röra vid dina filer, vare sig behörigheten finns eller inte.
Stänger du av den nekas nästa anrop från enheten. Tar du bort enheten försvinner behörigheten, och att para ihop den igen
återställer den inte.

Datorn visar vem som läst in vad: "Inläst av <enhet>: <modell> (grafikkort)". **Ta tillbaka** (på kortet och i Inställningar)
läser ut den modell som en enhet läste in. Den här datorns eget val kommer tillbaka och läses in vid nästa förfrågan.

### Två modeller samtidigt

Med Modellstyrning kan en bärbar dator hålla en andra modell inläst på den här datorn, till exempel en på grafikkortet och en i
systemminnet.
- Din egen modell ligger kvar på den första platsen. En enhets modell kommer på den andra platsen, så enheten trycker aldrig bort
  din modell bara för att få in sin egen.
- Varje plats har sin egen kö, så två modeller kan svara samtidigt. En förfrågan som anger den andra modellen går till den;
  allt annat går till din egen.
- Innan den läses in räknar värden vad den andra platsen redan använder mot dina gränser. En andra modell som inte får plats
  nekas ("inte tillräckligt med minne"). Inget stoppas tyst.
- Dina egna val gäller alltid. Om du väljer en annan modell, läser ut en, eller om din egen modell behöver minnet stoppas
  enhetens modell och enheten får besked.
- En enhets andra modell behålls aldrig inläst för alltid; den läses ut som alla andra när den står stilla.
- **Endast processor** kör en modell utan grafiklager och använder ungefär halva processorn, till exempel en hjälpmodell på
  processorn medan en annan använder grafikkortet.

[screenshot: Sidan Modeller med två modeller som lästs in av olika ägare]

### Enheter får ersätta modeller

**Inställningar > Andra enheter > Enheter får ersätta modeller** (standard: Av). Av: en enhet kan inte läsa ut en modell som dina egna appar
använder. På: det kan den, och dina appar läser in sin modell igen vid sin nästa förfrågan. Med två enheter behåller den som läser in
först sin modell.

---

## 12. Använda hemdatorn från en bärbar dator (klientläge)

Klientläget gör att Portal AI Host på en bärbar dator använder AI:n på en annan dator du har istället för att köra en modell själv. Apparna på den
bärbara datorn fungerar som vanligt.

### Så här ställer du in det

1. På hemdatorn, slå på **Låt andra enheter använda AI på den här datorn** och tryck på **Koppla en enhet** ([avsnitt 9](#9-låta-andra-enheter-använda-den-här-datorn)). Tryck på **Kopiera länk** och skicka länken till den bärbara datorn.
2. På den bärbara datorn, öppna **Inställningar > Hemdator** (eller välj **Använd min hemdator** i välkomstfönstret).
3. Under **Var AI:n körs**, välj **Använd min hemdator**. Ett fönster med **Använd min hemdator** öppnas. Klistra in länken med **Klistra in länk**, tryck på **Nästa**, kontrollera datorns namn och fingeravtryck och tryck sedan på **Parkoppla**. Ge den bärbara datorn ett namn.
4. Start visar nu datorns namn och en status: **Ansluten - hemmanätverk**, **Ansluten - via relä**, **Ansluter...** eller **Kan inte nås**.

[screenshot: fönstret för parkoppling på den bärbara datorn]

### Inställningar (Inställningar > Hemdator)

| Inställning | Val | Standard |
|---|---|---|
| Var AI:n körs | Den här datorn / Använd min hemdator | Den här datorn |
| Om hemdatorn inte kan nås | **Ingen** (apparna använder sin egen inbyggda AI) / **Använd den här bärbara datorns modell** (läs in vid behov) | Ingen |
| Anslutning utanför hemmet | **Automatisk** / **Manuell** (då gäller en omkopplare för **Använd relä** bara den här sessionen och återställs när appen stängs) | Automatisk |

- Första gången hemdatorn inte kan nås får du en fråga en gång om vad du vill göra; du kan ändra det här när som helst.
- **Koppla dator** parkopplar igen; **Koppla bort** glömmer datorn (modeller och nedladdningar blir kvar som de är); **Byt dator** (på Start) öppnar dessa inställningar; **Kör AI här** (på Start) lämnar klientläget och behåller parkopplingen sparad.
- Om hemdatorn har beviljat Modellstyrning visas **Modeller på <PC-namn>** med knappar för Läs in, Avlasta och placering, samt **Datorns modell för varje app**. Utan det står det på sidan "Be ägaren av <PC-namn> att slå på Modellstyrning för den här bärbara datorn".
- En bärbar dator i klientläge tar inte emot anslutningar från andra enheter och kan inte vara ett mellanled till din hemdator.

### Vad händer med den här bärbara datorns egna modeller

När du går in i klientläget avlastas den bärbara datorns inlästa modell för att frigöra minne. Modelfiler, nedladdningar och mappen med modeller
lämnas orörda. När du lämnar klientläget läses modellen in igen när du blir tillfrågad.

### Felsökning

- **Kan inte nås:** kontrollera att hemmadatorn är på och ligger i samma nätverk, eller slå på reläet.
- **"Den här bärbara datorn togs bort från datorn":** hemmadatorn har tagit bort den. Välj **Koppla igen**.
- **"Identiteten på \<PC\> har ändrats":** datorns certifikat matchar inte längre det som den bärbara datorn sparade. Om du inte
  förväntade dig detta, parkoppla inte igen. Annars, koppla bort och parkoppla sedan igen.
- **Parkoppling utifrån misslyckas:** parkoppla en gång hemma först; parkopplingslänken måste peka på en adress i ditt hemnätverk.
- **Pausad, tysta timmar, ett spel som körs eller en daglig gräns som är slut:** datorn berättar för den bärbara datorn varför, och den bärbara datorn använder sin reservlösning.

**Var det lagras:** den bärbara datorn sparar parkopplingen i värdens datafolder under `client\`. Enhetsnyckeln och token
skyddas för din Windows-användare. **Koppla bort** tar bort dem. Säkerhetskopior av mappen går inte att återställa på en annan Windows-användare.

---

## 13. Utanför hemmet: reläet och åtkomstnyckeln för relä

Reläet gör att en ihopkopplad enhet kan nå din PC var som helst. **Inställningar > Andra enheter > Nå den här PC:n också utanför
hemmet.**

- Din PC ansluter till en liten relätjänst. Reläet förmedlar bara krypterade data som det inte kan läsa, och det sparar inget
  innehåll. Varje enhet måste ändå vara ihopkopplad och signrar varje förfrågan.
- Statusraden visar **Går att nå utanför hemmet**, **Endast hemmanätverket**, **Ansluter till reläet...** eller **Går inte att nå
  reläet**.
- Det fungerar över den vanliga webbporten, så de flesta kontorsnätverk tillåter det.
- **Företagsenheter:** arbetsinnehåll hamnar på din privata PC. Kontrollera först reglerna på jobbet.

### Åtkomstnyckel för relä

**Inställningar > Andra enheter > Åtkomstnyckel för relä** (standard: av). När den är på kan bara enheter som ihopkopplats med
nyckeln i ihopkopplingskoden nå den här PC:n via reläet, vilket stoppar främlingar i att använda upp reläplatserna för din PC.

- Sätt på den **innan du ihopkopplar**. Enheter som ihopkopplats tidigare måste ihopkopplas på nytt för att använda reläet
  (hemmanätverket fungerar fortfarande).
- **Ny nyckel** skapar en ny nyckel efter en bekräftelse. Varje ihopkopplad enhet måste ihopkopplas på nytt för att använda
  reläet; hemma ändras inget. Att ta bort en enhet ändrar inte nyckeln, så använd **Ny nyckel** efter att du tagit bort en
  enhet som du inte litar på.
- Om nyckelfilen inte går att använda förblir reläet av i stället för öppet, och hemmanätverket fungerar fortfarande. En
  skadad nyckelfil läggs åt sidan under ett `.bad`-namn och skrivs aldrig över.
- Om strömbrytaren inte vill stanna på behöver relätjänsten kanske uppdateras på sin sida. Stäng av strömbrytaren igen.

**Gränser:** reläet begränsar hur snabbt och hur mycket en enhet kan skicka, så att inte en enda enhet can ösa på tjänsten.
Vanlig användning ligger långt under dessa gränser.

---

## 14. Integritet och kraschrapporter

- **Ingen analys eller spårning av användning.** Endast en kraschrapport kan lämna din PC, och bara om du lämnar den på.
- **Din text stannar på dina maskiner.** Frågor och svar sparas eller loggas aldrig av hosten. Loggarna innehåller bara antal,
  tidsåtgång och tillstånd.
- **Kraschrapporter är på som standard och du kan stänga av dem.** Om fönstret eller hosten i bakgrunden kraschar hjälper en kort rapport
  oss att rätta felet. Stäng av den när som helst i **Inställningar > Integritet > Skicka kraschrapporter**; då stoppar den direkt.
  Välkomstfönstret har samma val, markerat som standard, innan något skickas.
  - **Skickas:** typen av felet och var det inträffade (funktion- och modulnamn), app- och Windows-versioner, om det är en version
    från Microsoft Store, och om det kom från fönstret eller hosten.
  - **Skickas aldrig:** frågor eller svar, allt du skriver, filnamn eller mapsökvägar, ditt datornamn eller användarnamn, vilka appar
    som använder hosten, eller din IP-adress. Feltext kastas bort.
  - **Sparas i 90 dagar**, raderas sedan.
  - **Vad skickas** (Inställningar > Integritet) öppnar integritetssidan.
- **Allt krypteras** när det lämnar den här PC:n för en av dina andra enheter.
- **Integritetspolicy:** Om > **Integritetspolicy**.
- Frågor, eller en begäran om att radera en rapport: mindthaapp@gmail.com.

[screenshot: Inställningar > Integritet med omkopplaren för kraschrapporter]

---

## 15. Var datan lagras, säkerhetskopiering och borttagning

Allt ligger under appens egen datamapp. **Om > Öppna datamappen** öppnar den.

| Vad | Var (inuti datamappen) | Säkerhetskopiera? |
|---|---|---|
| Hämtade modeller | `models\`, eller `Portal AI Host Models\` inuti mappen du valde i Inställningar | Valfritt. De går att hämta igen. De är stora. |
| Inställningar | `settings.json` | Ja |
| Tillåtna appar och deras token | Värdens appbutik | Inte portabel (skyddad för din Windows-användare) |
| Kopplade enheter, gränser och förbrukningsstatistik | Värdens enhetsregister och en liten statistikfil per enhet | Inte portabel |
| Parkoppling av bärbar dator (clientläge) | `client\` | Inte portabel. Koppla igen på en ny PC. |
| Loggar | `logs\` (rullande, max 10 MB) | Nej |
| Upptäcktsfil för appar | `discovery\host.json` | Nej |

**Säkerhetskopiera:** stäng Portal AI Host och kopiera sedan datamappen. Inställningar och modeller kan återställas genom att du
kopierar dem tillbaka. Appbehörigheter, enhetsparkopplingar och token skyddas för din Windows-användare och din PC, så på en
ny PC måste du tillåta appar och parkoppla enheter igen.

**Ta bort:**
- *En modell:* **Modeller > Ta bort**. Endast filer som värden har hämtat raderas.
- *Restfiler:* **Modeller > Frigör utrymme**.
- *En enhet:* **Glöm** (Enheter på den här datorn) eller **Ta bort** (Inställningar).
- *En apps åtkomst:* **Ta bort åtkomst** (Enheter och appar).
- *Allt:* avinstallera appen. En egen modellmapp du har valt lämnas orörd; ta bort mappen `Portal AI Host Models`
  själv om du vill bli av med den.

Appen raderar aldrig något den inte har skapat, skriver aldrig över dina filer, och en modell du har lagt till själv tas bara
bort som värdens egen kopia (din originalfil lämnas orörd).

---

## HomeLab: är mina hemtjänster uppe?

HomeLab-fliken är en skrivskyddad statuspanel för servrarna och enheterna du kör hemma, till exempel en media server eller en NAS. Den kontrollerar bara om de svarar. Den startar, stoppar eller ändrar aldrig något på dem.

- **Lägg till tjänst** tar ett namn, en valfri grupp, vilken typ av kontroll som ska användas och adressen. En webbkontroll kräver en http://- eller https://-adress. En portkontroll kräver en port. En ping-kontroll faller tillbaka på porten om ping är blockerat.
- Varje kort visar en punkt och ett ord (Uppe, Långsam, Svarar inte, Pausad, Inte kontrollerad ännu). Håll muspekaren över ett kort för att se svarstiden och när det senast var uppe. Tryck Enter på ett kort för att redigera det, Delete för att ta bort det (du får frågan först) och Alt+Up och Alt+Down för att flytta det.
- Tjänsterna kontrolleras ungefär en gång per minut, några i taget, med en tidsgräns på 5 sekunder. En tjänst blir "Svarar inte" efter två misslyckade kontroller i rad. Du får en avisering per avbrott, och kontrollerna pausas när ett spel eller en app i helskärm körs.
- Som standard accepteras bara adresser på ditt hemnätverk. För en offentlig adress markerar du "Den här adressen ligger utanför mitt hem".
- Listan sparas i homelab.json i mappen för hostdata. Den innehåller aldrig lösenord eller tokens; en fil som gör det läses inte, och fliken säger ifrån.

## 16. Tangentbordsgenvägar

| Tangenter | Åtgärd |
|---|---|
| Ctrl+1 | Start |
| Ctrl+2 | Modeller |
| Ctrl+3 | Enheter och appar |
| Ctrl+4 | Den här datorns enheter |
| Ctrl+5 | Testa |
| Ctrl+, | Inställningar |
| F1 | Om |
| Ctrl+Enter | Fråga, på Testa |
| Esc | Stäng Nyheter eller en dialogruta |

Listan finns också under appmenyn > **Tangentbordsgenvägar**.

Utseende: **Inställningar > Utseende** erbjuder Tema (standard: din Windows-inställning), Fönstermaterial (Mica), Hörn
(Rundade), Täthet (Standard), Textstorlek (Normal) och Rörelse (Följ Windows). Windows högrekontrast använder alltid
enfasta systemfärger.

---

## 17. Felsökning och vanliga frågor

**Värden säger att den inte körs.** Tryck på **Starta Portal AI Host** på Start. Om den inte kan starta, starta om
PC:t; om det inte hjälper, installera om från Store.

**"En annan Windows-användare på den här PC:n kör redan Portal AI Host."** Be den användaren stänga det, eller logga in
som den användaren.

**Svaren är långsamma.** Se avsnitt 7. En modell som är för stor för ditt grafikkörminne körs delvis på processorn.

**En app säger att ingen AI är tillgänglig.** Kontrollera att appen är tillåten (Enheter och appar), att den inte är
pausad, och att en modell är installerad och inte för stor för PC:n.

**Det första svaret är långsamt, men de senare är snabba.** Modellen vilade. Den laddas vid den första förfrågan. Välj
**Behåll modellen inladdad** i Inställningar > Allmänt för att undvika det.

**Skickas mina data någonstans?** Nej. Frågor och svar stannar på dina enheter. Endast kraschrapporter kan lämna
(avsnitt 14), och du kan stänga av dem.

**Kan jag använda det utan internet?** Ja, så snart en modell är nedladdad.

**Kostar det något?** Nej.

**Vilken modell ska jag välja?** Den rekommenderade. Välj en mindre om PC:n känns långsam, en större om du vill ha
bättre svar och har minnet.

**Hakade nedladdningen upp vid "Kontrollerar nedladdningen"?** Vänta. Stora filer tar en minut att kontrollera.

**Vid parkoppling står det "för många enheter".** Gränsen är 16 enheter. Ta bort en.

**Var är systemfältikonen?** Klicka på pilen nära klockan för att visa dolda ikoner.

Om du fortfarande kör fast, använd **Om > Kopiera version**, skriv sedan till mindthaapp@gmail.com och klistra in
versionen i meddelandet.

---

## 18. Kommer senare

Det här är planerat och finns inte i appen ännu.

- **Modellkategorier på sidan Modeller:** grupperade efter uppgift (chatt och skrivande, kodning, resonemang, bildanalys, embeddings, tal)
  med filter och sökning.
- **Välja vilken modell som svarar**, och modeller som frågar varandra om hjälp, i AI Portal.
- **macOS-version.**

## 19. Support

- **Feedback och idéer:** Om > **Skicka feedback eller föreslå en idé**.
- **Frågor om support och integritet:** mindthaapp@gmail.com.
- **Version:** Om visar den, och **Kopiera version** lägger den på urklipp att klistra in i ditt meddelande.
- **Licenser:** Portal AI Host innehåller llama.cpp (MIT-licens), som kör modellerna på din PC. Modellerna laddas ner
  under sina egna licenser (Apache 2.0 eller MIT). Se Om.
