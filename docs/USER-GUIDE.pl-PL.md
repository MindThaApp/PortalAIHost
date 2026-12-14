# Portal AI Host: przewodnik użytkownika

Portal AI Host uruchamia model AI na Twoim komputerze i udostępnia go aplikacjom Portal. Twoje pytania i pliki pozostają
na Twoich własnych urządzeniach. Ten przewodnik wyjaśnia każdy element aplikacji, co robią jej ustawienia i co zrobić, gdy coś pójdzie nie tak.

Miejsca, w których powinna znaleźć się ilustracja, oznaczone są zapisem `[screenshot: ...]`.

## Co zawiera wersja ze Sklepu Microsoft Store

- Pobieraj i uruchamiaj modele czatu i tekstowe na swoim komputerze, z limitami pamięci i wyborem miejsca (karta graficzna, pamięć lub procesor).
- Udostępniaj je aplikacjom Portal na tym komputerze — z prośbą o zgodę przy każdej aplikacji.
- Karta HomeLab, która sprawdza, czy domowe serwery i urządzenia odpowiadają, oraz strona Aplikacje dla towarzyszących aplikacji Portal.
- Sparuj inne urządzenia w sieci domowej i używaj modeli tego komputera z laptopa.
- Strona Urządzenia: wstrzymanie urządzenia, limity dzienne, ciche godziny, modele, z których może korzystać każde z nich, tryb gry.
- Dwa modele naraz dla zaufanego urządzenia.
- Powiadomienia, raporty o awariach (włączone domyślnie, można je wyłączyć) i dane przechowywane na twoich własnych maszynach.

- Tworzenie obrazów i wideo, zapis do MP4 i łączenie klipów oraz skalowanie wideo na komputerach z Intel i AMD (x64).
- Głosy: mowa na tekst, odpowiedzi głosowe oraz nowy głos utworzony z krótkiego nagrania — tylko wtedy, gdy mówiący wyraził zgodę.
  Głosy wymagają komputera z Intelem lub AMD (x64).
- Klucz dostępu do przekaźnika (sekcja 13), teraz, gdy usługa przekaźnika została zaktualizowana.

**Jeszcze nie na komputerach z Arm:** tworzenie obrazów i wideo, narzędzia wideo i głosy. Czat i udostępnianie modeli działa tak jak na każdym komputerze.
Dźwięk w wideo MP4 korzysta z enkodera audio, który jest w Windows; jeśli twoje komputer go nie ma, dodaj pakiet Windows Media
Feature Pack w Ustawienia > Systemowe > Funkcje opcjonalne.

**Wyszukiwanie bibliotek zdjęć po znaczeniu:** aplikacje, które korzystają z Hosta, mogą poprosić go o opis zdjęć i słów w jednej wspólnej przestrzeni, więc bibliotekę zdjęć można przeszukiwać po tym, co widać na zdjęciach, w wielu językach. Dzieje się to tylko na tym komputerze i wymaga komputera z Intelem lub AMD (x64).

## Spis treści

1. [Szybki start](#1-szybki-start)
2. [Wymagania systemowe, instalacja, aktualizacja, odinstalowanie](#2-wymagania-systemowe-instalacja-aktualizacja-odinstalowanie)
3. [Orientacja w aplikacji](#3-orientacja-w-aplikacji)
4. [Modele](#4-modele)
5. [Aplikacje i uprawnienia](#5-aplikacje-i-uprawnienia)
6. [Wypróbuj](#6-wypróbuj)
7. [Ustawienia wydajności](#7-ustawienia-wydajności)
8. [Powiadomienia](#8-powiadomienia)
9. [Pozwalanie innym urządzeniom korzystać z tego komputera](#9-pozwalanie-innym-urządzeniom-korzystać-z-tego-komputera)
10. [Urządzenia na tym komputerze](#10-urządzenia-na-tym-komputerze)
11. [Sterowanie modelem i dwa modele naraz](#11-sterowanie-modelem-i-dwa-modele-naraz)
12. [Korzystanie z komputera domowego z laptopa (tryb klienta)](#12-korzystanie-z-komputera-domowego-z-laptopa-tryb-klienta)
13. [Poza domem: przekaźnik i klucz dostępu do przekaźnika](#13-poza-domem-przekaźnik-i-klucz-dostępu-do-przekaźnika)
14. [Prywatność i raporty o awariach](#14-prywatność-i-raporty-o-awariach)
15. [Gdzie są przechowywane Twoje dane, kopia zapasowa i usuwanie](#15-gdzie-są-przechowywane-twoje-dane-kopia-zapasowa-i-usuwanie)
16. [Skróty klawiszowe](#16-skróty-klawiszowe)
17. [Rozwiązywanie problemów i FAQ](#17-rozwiązywanie-problemów-i-faq)
18. [Zaplanowane na później](#18-zaplanowane-na-później)
19. [Wsparcie](#19-wsparcie)

---

## 1. Szybki start

1. Zainstaluj Portal AI Host z Microsoft Store i otwórz go.
2. Okno powitalne sprawdza komputer (pamięć, karta graficzna, wolne miejsce na dysku) i zaleca jeden model. Wybierz
   **Uruchom z zalecanymi ustawieniami** albo **Pobierz**, jeśli chcesz wybrać model samodzielnie. **Wybiorę później** pomija ten krok.
3. Szukaj ikony w zasobniku, obok zegara. Portal AI Host czeka tam po cichu. Kliknij ją, żeby szybko sprawdzić status.
4. Otwórz **Wypróbuj** i zadaj krótkie pytanie, żeby sprawdzić, czy model działa.
5. Za pierwszym razem, gdy aplikacja Portal chce skorzystać z AI, pojawi się monit z prośbą o zezwolenie lub odmowę.

[screenshot: okno powitalne z zalecanym modelem]

Jeśli na laptopie chcesz zamiast tego korzystać z AI komputera domowego, wybierz **Użyj mojego komputera domowego** w oknie powitalnym. Zobacz
[sekcja 12](#12-korzystanie-z-komputera-domowego-z-laptopa-tryb-klienta).

**Darmowy czy płatny:** Portal AI Host jest darmowy. Żadna funkcja opisana w tym przewodniku nie wymaga konta, logowania ani zakupu.

---

## 2. Wymagania systemowe, instalacja, aktualizacja, odinstalowanie

### Wymagania

| | Minimalne | Zalecane |
|---|---|---|
| Windows | Windows 11 (21H2, kompilacja 22000) lub nowszy, x64 lub Arm64 | To samo |
| Pamięć | 8 GB | 16 GB lub więcej (32 GB lub więcej dla dużych modeli) |
| Grafika | Brak (wtedy model działa na procesorze, co jest wolniejsze) | Karta graficzna z obsługą Vulkan i 8 GB pamięci wideo lub więcej (AMD, NVIDIA lub Intel) |
| Wolne miejsce na dysku | 5 GB | 25 GB |

Każdy model ma od 2 do 20 GB. Komputery z Arm64 uruchamiają model na procesorze. Połączenie z internetem jest potrzebne tylko do pobierania
modeli i do przekazywania; gdy model jest już na komputerze, działa offline.

### Instalacja

Zainstaluj aplikację z Microsoft Store. Nic więcej nie jest potrzebne: ani Pythona, ani wiersza poleceń, ani innego oprogramowania. Silnik AI
jest częścią aplikacji.

### Uruchamiaj wraz z Windows

**Ustawienia > Ogólne > Uruchamiaj wraz z Windows** (domyślnie wyłączone, poza oknem powitalnym z opcją „Uruchamiaj z zalecanymi
ustawieniami", która włącza tę opcję). Gdy jest włączona, Portal AI Host czeka w zasobniku po zalogowaniu, więc aplikacje mogą korzystać
z niego od razu.
- Jeśli przełącznik informuje, że jest dostępny tylko w zainstalowanej aplikacji, używasz wersji deweloperskiej.
- Jeśli wyłączyłeś to w Menedżerze zadań (Aplikacje startowe), włącz to ponownie tam.
- Jeśli ustawienie określa Twoja organizacja, przełącznik jest zablokowany.

### Aktualizacja

Sklep aktualizuje aplikację. Po aktualizacji jeden raz otwiera się okno **Co nowego**. Możesz je otworzyć ponownie z menu aplikacji.
Modele po aktualizacjach zostają tam, gdzie są.

### Odinstalowanie

Usuń aplikację w **Ustawienia systemu Windows > Aplikacje**. Modele w domyślnym folderze są przechowywane w danych samej aplikacji i
zostają usunięte razem z nią. Własny folder na modele, który wybrałeś, pozostaje nienaruszony. Jeśli chcesz coś zachować, zobacz
[sekcję 15](#15-gdzie-są-przechowywane-twoje-dane-kopia-zapasowa-i-usuwanie) przed odinstalowaniem.

---

## 3. Orientacja w aplikacji

Po lewej stronie znajdziesz listę tych stron. Gdy okno jest wąskie, lista chowa się za przyciskiem menu.

| Strona | Do czego służy | Skrót |
|---|---|---|
| Strona główna | Status, aktywny model, użycie pamięci, aplikacja korzystająca z AI w tej chwili | Ctrl+1 |
| Modele | Pobieranie, używanie i usuwanie modeli. Dwie karty: **Modele** i **Pobierania** | Ctrl+2 |
| Urządzenia i aplikacje | Zezwianie na aplikacje Portal albo ich usuwanie, wstrzymywanie ich, ustawianie priorytetu | Ctrl+3 |
| Urządzenia tego komputera | Laptopy i telefony sparowane z tym komputerem (zob. [sekcja 10](#10-urządzenia-na-tym-komputerze)) | Ctrl+4 |
| Wypróbuj | Zadaj modelowi jedno krótkie pytanie | Ctrl+5 |
| HomeLab | Czy moje domowe serwery działają? (zob. [HomeLab](#homelab-czy-moje-domowe-usługi-działają)) | |
| Aplikacje | Znajdź i otwórz aplikacje towarzyszące Portal, które współpracują z Hostem | |
| Ustawienia | Wszystko, co można skonfigurować | Ctrl+, |
| O programie | Wersja, licencje i opinie | F1 |

W menu aplikacji znajdziesz Ustawienia, Skróty klawiszowe, Co nowego i O programie.

**Karta Pobierania.** Modele, które pobierasz, oraz zakończone lub nieudane pobierania znajdziesz na karcie **Pobierania**
strony Modele, więc Strona główna skupia się na tym, co działa teraz. Mała odznaka na karcie pokazuje, gdy coś jest w toku.

**Strona Aplikacje.** Wypisuje aplikacje towarzyszące Portal zainstalowane na tym komputerze, z przyciskiem otwierającym każdą
z nich, a także podpowiada te, których jeszcze nie masz. **Odśwież** sprawdza jeszcze raz, a **Przywróć odrzucone sugestie**
przywraca podpowiedzi, które wcześniej zamknąłeś.

**Ustawienia** otwierają się na stronie głównej z kartami statusu na żywo i polem wyszukiwania, a niżej krótka lista tematów:
AI na tym komputerze, Szybkość i pamięć, Modele i miejsce, Inne urządzenia, Wygląd i działanie, Prywatność, Współpracuje z
i Dostęp narzędzi. Rzadziej używane opcje kryją się w **Dostrajanie**, a każdy temat ma przycisk **Przywróć domyślne**.
Starsze nazwy używane w tym przewodniku odpowiadają tym tematom: Wydajność znajdziesz w Szybkość i pamięć, Wygląd w
Wygląd i działanie, a Ogólne, Powiadomienia i System są dostępne przez pole wyszukiwania.

**Pasek aktualizacji.** W wersji ze Sklepu pasek u góry informuje, gdy Microsoft Store ma nowszą wersję, i zawiera przycisk
otwierający stronę w sklepie. Zamknij go, żeby go ukryć. Aplikacja sama niczego nie pobiera ani nie instaluje.

**Strona główna** pokazuje, czy AI jest w stanie Gotowe, Odpowiada, Przygotowywanie modelu, Odpoczywa (model budzi się, gdy
poprosi go aplikacja) czy nie ma jeszcze modelu. **TERAZ** pokazuje, która aplikacja otrzymuje odpowiedź i ile mniej więcej
słów na sekundę. Pokazuje też, ile pamięci i pamięci grafiki zużywa model, oraz przycisk **Załaduj teraz** / **Wyładuj teraz**. **DZIŚ** zlicza
żądania każdej aplikacji. Karta stanu mówi „Wszystko w porządku" albo wypisuje, co wymaga uwagi — z naprawą jedną kliknięciem,
taką jak Załaduj model, Uruchom silnik ponownie, Sprawdź pliki czy Otwórz ustawienia wydajności.

[screenshot: strona główna, gdy aplikacja korzysta z modelu]

Ikona w tacki systemowej otwiera małe wyskakujące okienko: model, pamięć, ostatnie żądanie i kolejkę, z przyciskami **Otwórz aplikację** i **Wyładuj model**.

[screenshot: wyskakujące okienko w tacki systemowej]

Jeśli program hosta nie działa, Strona główna proponuje **Uruchom Portal AI Host**. Jeśli zamknął się nieszpodziewanie więcej niż raz, pasek **Tryb awaryjny** informuje, że uruchomił się z ostrożnymi ustawieniami. Twoje aplikacje nadal działają; uruchom komputer ponownie, jeśli będzie się to powtarzać.

---

## 4. Modele

Model to sztuczna inteligencja, która wykonuje pracę. **Modele** (Ctrl+2) wyświetlają listę tego, co masz, i tego, co możesz dodać.

### Zalecany model

Podczas pierwszego uruchomienia i na stronie Strona główna zalecany jest „najlepszy model dla tego komputera”, wraz z prostym wyjaśnieniem opartym na pamięci komputera, pamięci graficznej i wolnym miejscu na dysku. Gdy dostępny stanie się lepszy model, pasek pokaże **Dostępny jest lepszy model**.
Twój obecny model działa, dopóki nowy nie będzie gotowy, a to Ty decydujesz, kiedy usuniesz stary.

### Pobieranie modelu

1. Otwórz **Modele**. Wybierz model w sekcji **Modele, które możesz dodać**.
2. Naciśnij **Pobierz**. Pasek pokaże postęp i pozostały czas.
3. **Wstrzymaj** i **Wznów** możesz użyć w dowolnym momencie. **Zatrzymaj** odrzuca już pobraną część (po potwierdzeniu).
4. Host sprawdza pobrane pliki, zanim ich użyje.
5. Gdy pobieranie się zakończy, naciśnij **Użyj tego modelu**.

Postęp każdego pobierania jest widoczny na karcie **Pobierania** na stronie Modele. Pobierania można wznowić po ponownym uruchomieniu, a pliki są sprawdzane po kolei. Do pobierania potrzebne jest wystarczająco dużo wolnego miejsca na dysku; jeśli go brak,
strona podaje, ile brakuje, i proponuje **Zmień folder w Ustawieniach**. Komputer jest utrzymywany „na jawie” na czas pobierania
(Ustawienia > Wydajność, włączone domyślnie).

[screenshot: Strona Modele z trwającym pobieraniem]

Model oznaczony jako „Ten model może być za duży dla tego komputera” nadal można pobrać, ale może działać wolno albo się nie zmieścić.

### Szczegóły, Sprawdź pliki, Pobierz ponownie, Usuń

- **Szczegóły** pokazują, do czego model jest dobry, o czym warto pamiętać, ile pamięci potrzebuje, na jakiej licencji, kiedy był ostatnio
  używany i ile miejsca zajmuje.
- **Sprawdź pliki** ponownie sprawdza model na dysku. Nigdy niczego nie usuwa. Uszkodzony model jest oznaczony jako **Uszkodzony**.
- **Pobierz ponownie** (w przypadku uszkodzonego modelu) usuwa uszkodzoną kopię i pobiera ją jeszcze raz. Nic więcej nie zostaje usunięte.
- **Usuń** usuwa model z tego komputera po potwierdzeniu, które informuje, ile miejsca się zwolni. Jeśli model jest w użyciu,
  host najpierw zwalnia go z pamięci i pyta, co używać dalej. Usuwane są tylko pliki, które pobrał host.

### Dodaj własny model

**Dodaj model** pozwala wybrać plik `.gguf`. Host tworzy własną kopię w folderze z modelami. Twój oryginał nigdy nie jest
zmieniany ani przenoszony. Wiersz jest oznaczony jako **Dodany przez Ciebie**, a host nie potrafi oszacować, ile pamięci taki model potrzebuje, więc po prostu wypróbuj go i sprawdź. **Usuń** w takim przypadku usuwa tylko kopię hosta.

### Korzystanie z istniejących modeli na tym komputerze (bez kopiowania, tylko do odczytu)

Portal AI Host może też znaleźć modele `.gguf`, które masz już w innych aplikacjach, bez ich kopiowania:

- **Automatyczne sprawdzanie przy uruchomieniu:** szybkie sprawdzenie w tle (do 3 sekund) przeszukuje znane lokalizacje w poszukiwaniu Ollama, LM Studio,
  pamięci podręcznej Hugging Face, Jan, GPT4All, ComfyUI oraz wszystkich folderów, które dodałeś. Znalezione modele mają znacznik źródła (na przykład
  **Z Ollama** lub **Z LM Studio**).
- **Szukaj modeli:** na stronie **Modele** skanuje Twoje dyski w poszukiwaniu plików `.gguf` i `.safetensors` o rozmiarze co najmniej
  100 MB (do 60 sekund, z paskiem postępu i przyciskiem **Anuluj**). Pomijane są katalogi Windows, Program Files, `$Recycle.Bin`, foldery systemowe
  oraz obiekty zastępcze w chmurze OneDrive.
- **Wybierz folder** oraz **Ustawienia > Modele > Inne foldery modeli:** wybierz folder do obserwowania pod kątem modeli albo wyświetl
  i usuń obserwowane foldery w Ustawieniach.
- **Tylko do odczytu, w oryginalnej lokalizacji:** wykryte pliki nigdy nie są kopiowane, przenoszone, przemianowywane, zmieniane ani usuwane.
  Nieobsługiwane formaty (takie jak `.safetensors` lub pliki `.gguf` przeznaczone wyłącznie do generowania obrazów) są wyszarzone, a powód
  można zobaczyć w podpowiedzi. Jeśli plik zniknie z dysku, zostanie oznaczony jako **Brakujący**; wybranie opcji **Usuń z listy**
  tylko zapomina ścieżkę.
### Presety LoRA i Szybkie (Lightning)

- **Filtr LoRA:** Na stronie **Modele** wybierz filtr **LoRA**, aby zobaczyć adaptery LoRA. Lokalne pliki LoRA
  (`.safetensors`, `.ckpt`, `.pt`) znalezione w folderach `loras` (Host `<models>\loras` i ComfyUI `models\loras`) są wyświetlane
  tylko do odczytu, w oryginalnej lokalizacji, bez kopiowania, przenoszenia ani zmieniania plików oryginalnych.
- **Dopasowanie modelu bazowego:** Każdy LoRA zapisuje rodzinę modelu bazowego, do którego jest przeznaczony (na przykład `SDXL`, `Wan 2.1`, `Wan 2.2`
  lub `Qwen-Image`). Zadania generowania obrazów i wideo obsługują do 8 plików LoRA z siłą `0.0`–`2.0` i blokują niezgodne pary
  modeli bazowych komunikatem błędu jeszcze przed uruchomieniem.
- **Preset Szybkie (Lightning):** Obsługiwane modele obrazów i wideo mają przełącznik **Szybkie (Lightning)** na stronie **Modele**,
  a zadania obraz/wideo akceptują `speed_preset: "fast_lightning"`. Użycie `speed_preset: "fast_lightning"` ustawia liczbę kroków i CFG
  na wartości opisane dla LoRA (4 kroki, CFG 1.0, próbnik `euler` dla SDXL, Wan 2.1 i Wan 2.2, a także Qwen-Image
  w wersjach Personal) i dołącza pasującą LoRA Lightning, jeśli zostanie znaleziona w Twoich folderach `loras`.
- **Licencje Store vs Personal:** Wpisy katalogu i presety o licencji niekomercyjnej lub niejasnej (na przykład Qwen-Image
  Lightning na licencji Qwen Research License) są dostępne tylko w wersjach Personal i nie są uwzględniane w katalogu wersji Store
  ani w presetach Lightning; pliki LoRA wykryte lokalnie pozostają widoczne w trybie tylko do odczytu.

### Zwolnij miejsce

**Zwolnij miejsce** wypisuje resztki, które sama aplikacjatu utworzyła: niedokończone pobierania, których nic nie wznawia, stare kopie pozostałe po
przeniesieniu modeli oraz modele, które sprawdzenie uznało za uszkodzone. Zanim cokolwiek zniknie, musisz się zgodzić. Modele, z których korzystasz, i pliki,
które dodałeś samodzielnie, nigdy nie trafiają na listę. Niedokończone pobierania, które nadal można wznowić, są przechowywane przez tydzień.

### Folder modeli i przenoszenie modeli

**Ustawienia > Folder modeli** określa, gdzie trafiają nowe pobierania. Zostaw to pole puste, jeśli chcesz użyć domyślnego folderu; wpisz pełną ścieżkę, na przykład
`D:\Models`, i naciśnij Enter. Modele, które już pobrałeś, nie są przenoszone ani usuwane. Zostają tam, gdzie są, i dalej widnieją na liście.
Aby je przenieść, zatwierdź **Przenieś tam moje modele**. Zostaną skopiowane, sprawdzone, a stare kopie usunięte dopiero potem. Model
w użyciu jest na czas tego działania zwalniany z pamięci, a **Anuluj przenoszenie** pozostawia wszystko bez zmian.

### Budżet pamięci i paski

Paski **Budżet pamięci** na stronie Modele pokazują pamięć RAM i pamięć karty graficznej: ile zużywają załadowane modele, ile jest
zarezerwowane na czas ładowania modelu i ile zostaje wolne w odniesieniu do twoich limitów (zobacz
[sekcja 7](#7-ustawienia-wydajności)). Ładowanie, które przekroczyłoby twój limit pamięci, jest odrzucane z prostym wyjaśnieniem, zanim
cokolwiek zostanie zatrzymane.

[screenshot: paski Budżet pamięci z dwoma załadowanymi modelami]

### Umiejscowienie: karta graficzna, pamięć czy tylko procesor

O tym, gdzie uruchamiany jest model, decyduje **Ustawienia > Wydajność > Uruchamiaj na** (Automatycznie, Karta graficzna, Procesor). Model, który
nie mieści się na karcie graficznej, działa częściowo na procesorze (wolniej). Zobacz też umiejscowienie dla pojedynczego modelu w
[sekcja 11](#11-sterowanie-modelem-i-dwa-modele-naraz), które obejmuje opcję **Tylko procesor**.

### Limity: darmowe czy płatne

- Wszystkie modele na liście są darmowe do użytku komercyjnego (licencje Apache 2.0 lub MIT); każdy model pokazuje swoją licencję.
- Modele pobierane są ze stron wydawców na Hugging Face. Host akceptuje tylko zaufaną, podpisaną listę modeli.
  Jeśli nie może jej wczytać, pasek pokazuje **Lista modeli niedostępna**; modele, które już są na tym komputerze, nadal działają.

### Rozwiązywanie problemów

- *Na liście nie ma modeli do pobrania:* sprawdź połączenie z internetem i naciśnij **Spróbuj ponownie** na karcie Strona główna.
- *Pobieranie zatrzymuje się:* naciśnij **Wznów**; jeśli brakuje wolnego miejsca, zwolnij trochę miejsca lub zmień folder.
- *Model „może być za duży”:* wybierz mniejszy albo zmniejsz obciążenie w Ustawienia > Wydajność.

---

## 5. Aplikacje i uprawnienia

Otwórz **Urządzenia i aplikacje** (Ctrl+3).

- **Czeka na Twoją odpowiedź:** tutaj pojawia się aplikacja, która poprosiła o dostęp do AI, razem z monitem („Czy Voice Portal ma korzystać z AI na tym
  komputerze?”). Wybierz **Zezwól**, **Nie zezwalaj** albo **Zdecyduję później**. Monit pokazuje, czy aplikacja jest Zweryfikowaną aplikacją Portal,
  zainstalowaną aplikacją, która nie jest aplikacją Portal, czy niezweryfikowaną (wtedy podaje, skąd jest uruchamiana; zezwól na nią tylko wtedy, gdy
  to Ty ją uruchomiłeś).
- **Aplikacje, które mogą korzystać z hosta AI:** przy każdej dozwolonej aplikacji widzisz liczbę zapytań z dzisiaj oraz informację, kiedy była ostatnio używana.
  - **Wstrzymaj** odrzuca nowe żądania, dopóki jej nie wznowisz; aplikacja zachowuje przy tym dostęp.
  - **Priorytet** (Wysoki, Normalny, Niski) decyduje, która aplikacja zostanie obsłużona pierwsza, gdy kilka aplikacji pyta naraz. Żądania interaktywne
    mają pierwszeństwo przed pracą wsadową, a żądanie, które długo czeka, jest przesuwane w górę, więc aplikacja z niskim priorytetem nigdy nie zostanie pominięta.
  - **Usuń dostęp** blokuje aplikację, dopóki ponownie jej nie zezwolisz. Na chwilę pojawia się wtedy **Cofnij**.

Aplikacje muszą zapytać, zanim zaczną korzystać z hosta. Host nasłuchuje tylko na tym komputerze, chyba że włączysz udostępnianie innym urządzeniom
(sekcja 9).

[screenshot: Strona Urządzenia i aplikacje z jedną czekającą aplikacją i jedną dozwoloną aplikacją]

Deweloperzy: host udostępnia zgodne z OpenAI lokalne API pod adresem `http://127.0.0.1:41870` (chat completions ze strumieniowaniem,
embeddings, lista modeli). Zobacz `api-v1.md`.

**Gdzie to jest przechowywane:** dozwolone aplikacje i ich tokeny trzymane są w folderze danych hosta, chronionym dla Twojego użytkownika systemu Windows.
Usunięcie dostępu aplikacji usuwa też jej token.

### Dostęp narzędzi

Dostęp narzędzi pozwala skryptowi, edytorowi albo programowi wiersza poleceń na tym komputerze korzystać tutaj z AI bez pośrednictwa aplikacji.
Domyślnie jest wyłączony. Otwórz **Ustawienia > Dostęp narzędzi**, włącz go i wybierz **Utwórz token**. Sprawdź nazwę i limity (co token może robić
i, jeśli chcesz, kiedy przestaje działać), a potem go utwórz. Token jest pokazany tylko raz, więc skopiuj go od razu do narzędzia. Tokeny działają
tylko na tym komputerze, nigdy z innych urządzeń. **Unieważnij** natychmiast odcina narzędzie; token zostaje na liście, wyszarzony.

### Współpracuje z

„Współpracuje z” pozwala tej aplikacji korzystać z modeli innych aplikacji, które już działają na tym komputerze, takich jak Ollama, LM Studio czy Jan. Domyślnie jest wyłączone. Otwórz **Ustawienia > Współpracuje z**, włącz **Użyj aplikacji, które już mam** i wybierz **Szukaj ponownie**, żeby zobaczyć, które z tych aplikacji są uruchomione. Wybierz **Dodaj** przy tych, których chcesz używać, albo **Dodaj ręcznie**, żeby wpisać adres, na przykład 127.0.0.1:8080. Te aplikacje działają przez adres, który publikują na tym komputerze, a akceptowane są tylko adresy z tego komputera. Jeśli aplikacja prosi o klucz API, wklej go raz: zostaje na tym komputerze, chroniony dla Twojego konta Windows, i nigdy nie jest pokazywany ponownie. Przy każdej aplikacji widać, czy działa i ile ma modeli, a to, co potrafi dany model, opisano słowami; gdy aplikacja tego nie podaje, pojawia się „Nie zgłoszone przez tę aplikację”, a Ty możesz samodzielnie zaznaczyć daną możliwość, jeśli wiesz, że model ją ma. Następnie otwórz **Urządzenia i aplikacje** i włącz **Używaj modeli z uruchomionych aplikacji, takich jak Ollama** dla każdej aplikacji, której zezwolisz; domyślnie jest to wyłączone. **Usuń** usuwa tylko połączenie — z drugiej aplikacji nic nie znika. Ta aplikacja nie jest powiązana z tymi aplikacjami; ich nazwy służą jedynie wskazaniu, z których może korzystać.

### Edytory i aplikacje czatowe (MCP), tylko w wersji osobistej

Wersja osobista zawiera mały program `portal-ai-host-mcp.exe`, który pozwala editorom i aplikacjom czatowym obsługującym MCP korzystać z modeli na tym komputerze. Otwórz **Ustawienia > Dostęp narzędzi**. Na karcie **Edytory i aplikacje czatowe (MCP)** wybierz **Utwórz token dla MCP** (zaznacza czat i embeddings, a Ty możesz to sprawdzić przed utworzeniem tokenu), a potem wybierz **Kopiuj konfigurację** i wklej tekst w ustawieniach MCP w aplikacji. Wklej swój token tam, gdzie tekst mówi „wklej tutaj token narzędzia”: skopiowany tekst nigdy nie zawiera tokenu. Karta pokazuje, gdzie znajduje się program; gdy nie jest obok aplikacji, dostajesz go razem z wersją osobistą. Program ma dostęp tylko do tego komputera, a **Unieważnij** w sekcji Dostęp narzędzi zatrzymuje go natychmiast.

---

## 6. Wypróbuj

**Wypróbuj** (Ctrl+4) sprawdza, czy model działa. Wpisz krótkie pytanie i naciśnij **Zapytaj** (lub Ctrl+Enter). **Zatrzymaj** przerywa
odpowiedź, a **Wyczyść** czyści stronę. Podpowiadane są gotowe pytania. Pokazuje, ile czasu zajęły pierwsze słowa i jaka jest
prędkość w tokenach na sekundę. Nic, co tu wpiszesz, nie jest zapisywane.

[screenshot: Wypróbuj z odpowiedzią i linią z pomiarem czasu]

---

## 7. Ustawienia wydajności

**Ustawienia > Wydajność** sprawia, że AI nie spowalnia twojego komputera. Zmiany obowiązują od razu; model, który już się nie mieści,
zostaje przeładowany z nowymi limitami albo wyładowany (na dysku zostaje). **Przywróć wartości domyślne** przywraca tę sekcję.

| Ustawienie | Co robi | Wartość domyślna |
|---|---|---|
| Wydajność | Preset: **Cicho** (około połowa szybkości, komputer nadal dobrze reaguje), **Zrównoważony** (dobra szybkość, twoje programy mają pierwszeństwo), **Szybki** (najszybsze odpowiedzi, inne programy mogą zwolnić), **Własne** | Zrównoważony |
| Maksymalna pamięć dla AI | AI nigdy nie użyje więcej pamięci, niż ta wartość | 80% pamięci komputera |
| Zawsze zostaw wolne | Pamięć zostawiona dla twoich innych programów | Ustalane przez preset |
| Uruchamiaj na | **Automatycznie** (karta graficzna, gdy pomaga), **Karta graficzna** (najszybciej, jeśli model się mieści), **Procesor** (wolniej, zostawia kartę graficzną wolną dla gier) | Automatycznie |
| Pamięć karty graficznej dla AI | Limit pamięci karty graficznej, z którego może korzystać AI | Ustalane przez preset |
| Rdzenie procesora | Mniej rdzeni sprawia, że komputer lepiej reaguje | Ustalane przez preset |
| Priorytet | **Niski** (twoja własna praca najpierw) lub **Normalny** | Niski |
| Maksymalne obciążenie procesora | Górny limit obciążenia procesora | Bez limitu (100%) |
| Zwalniaj, gdy | AI działa z najniższym priorytetem i używa maksymalnie połowy procesora, a gdy to się skończy, wraca do normalnego trybu. Wybierz dowolne: gra lub program pełnoekranowy jest uruchomiony, komputer działa na baterii, aplikacja Portal jest zajęta zadaniem na żywo, na przykład dyktowaniem | Pełnoekranowy program, bateria i zajęta aplikacja są włączone |

**Harmonogram zadań wsadowych w tle** (w temacie Szybkość i pamięć) steruje zadaniami w tle w kolejce: możesz wstrzymać je, gdy komputer
działa na baterii, wstrzymać je na czas gry lub wymagającej grafiki pracy oraz opcjonalnie uruchamiać je tylko w nocy, w godzinach,
które sam wybierzesz. Czat, dyktowanie i aplikacje, z których korzystasz, nigdy nie czekają na te zadania. Zadania obrazu i wideo,
które były w toku, gdy Host został ponownie uruchomiony, są dokończone po restarcie.

W sekcji **Zwalniaj pamięć w stanie bezczynności** w **Ustawienia > Ogólne** wybierasz **Trzymaj model załadowany**, **Po 5 minutach**
lub **Po 10 minutach** (domyślnie 10 minut, 5 na baterii). Model wczyta się ponownie następnym razem, gdy aplikacja go poprosi.
Zachowanie go w pamięci przyspiesza odpowiedzi, ale cały czas zajmuje pamięć.

Podsuwowe podpowiedzi mówią, czy wybrana pamięć pozwala zmieścić model w całości na karcie graficznej, częściowo na procesorze,
czy tylko na procesorze, a gdy bieżący model się nie mieści, proponują mniejszy model.

[screenshot: Ustawienia > Wydajność]

**Rozwiązywanie problemów:** powolne odpowiedzi na komputerze z kartą graficzną zwykle oznaczają, że model mieści się na karcie graficznej tylko częściowo. Wybierz
mniejszy model albo zwiększ wartość Pamięć karty graficznej dla AI. Jeśli komputer zacina się podczas pracy, wybierz Cicho lub zmniejsz Maksymalne obciążenie procesora.

---

## 8. Powiadomienia

**Ustawienia > Powiadomienia** odpowiada za krótkie komunikaty Windows, które pojawiają się, gdy coś wymaga
Twojej uwagi, a okno jest zamknięte. Pozostają ciche, gdy na wierzchu działa program pełnoekranowy, i nigdy nie powtarzają się częściej niż raz na kilka minut.

| Przełącznik | Znaczenie |
|---|---|
| Pobieranie modelu się zakończy lub nie powiedzie | Domyślnie włączone |
| Aplikacja prosi o zgodę | Domyślnie włączone |
| Silnik AI się zatrzymuje lub kontrola się nie powiedzie | Domyślnie włączone |
| Urządzenie paruje się lub łączy spoza domu | Domyślnie włączone (alerty z [sekcji 10](#10-urządzenia-na-tym-komputerze)) |

Każde z nich można wyłączyć osobno. Opcja **Przywróć ustawienia domyślne** na tej samej stronie przywraca je do początkowych wartości.

---

## 9. Pozwalanie innym urządzeniom korzystać z tego komputera

**Ustawienia > Inne urządzenia.** Domyślnie wyłączone. Po włączeniu twój własny laptop lub inny komputer w domowej sieci może
poprosić o dostęp do AI tego komputera. Urządzenie musi najpierw zostać sparowane kodem, a każda aplikacja na nim nadal wymaga
twojego zatwierdzenia.

### Sparuj urządzenie

1. Włącz **Pozwól innym urządzeniom korzystać z AI tego komputera**. Windows może poprosić o zezwolenie na regułę sieciową.
2. Naciśnij **Sparuj urządzenie**. Pojawi się kod i kod QR, a **Kopiuj link** kopiuje link parowania.
3. Na drugim urządzeniu otwórz aplikację Portal (lub Portal AI Host w trybie klienta, [sekcja 12](#12-korzystanie-z-komputera-domowego-z-laptopa-tryb-klienta)), wybierz połączenie z komputerem, a potem zeskanuj kod, wpisz go ręcznie albo wklej link.
4. Zanim wyśle cokolwiek, sprawdza, czy rozmawia z tym komputerem, a następnie pokazuje jego nazwę i odcisk palca do potwierdzenia.

Kod działa jednorazowo, przez 5 minut, dla jednego urządzenia. Błędne próby zużywają go; wygeneruj nowy za pomocą **Sparuj
urządzenie**. **Anuluj parowanie** przerywa cały proces.

[screenshot: kod parowania i kod QR]

### Sparowane urządzenia

Każde sparowane urządzenie jest na liście z godziną ostatniego użycia i przyciskiem **Usuń**. Usunięcie urządzenia natychmiast
odbiera mu dostęp, a żądania właśnie w drodze zostają przerwane. Aby wrócić, musi sparować się ponownie. Maksymalnie **16**
urządzeń może być sparowanych.

### Inne ustawienia w tej karcie

- **Dostęp do tego komputera także spoza domu** (przekaźnik), zob. [sekcja 13](#13-poza-domem-przekaźnik-i-klucz-dostępu-do-przekaźnika). Domyślnie: włączone, gdy włączone są inne urządzenia.
- **Klucz dostępu do przekaźnika**, zob. sekcja 13. Domyślnie: wyłączone.
- **Urządzenia mogą zastępować modele**, zob. [sekcja 11](#11-sterowanie-modelem-i-dwa-modele-naraz). Domyślnie: wyłączone.

**Co przechodzi przez sieć:** żądania i odpowiedzi podróżują między twoimi urządzeniami w formie zaszyfrowanej. Połączenie w sieci
domowej korzysta z certyfikatu, który urządzenie przypięło sobie podczas parowania. Nic nie trafia na nasz serwer, z wyjątkiem
opcjonalnego „ślepego" przekaźnika (sekcja 13).

**Rozwiązywanie problemów:** *Urządzenie nie może znaleźć tego komputera:* sprawdź, czy oba są w tej samej sieci, czy ten komputer
nie uśpiony i czy host jest uruchomiony. *Kod jest „nieprawidłowy" albo „wygasł":* wygeneruj nowy. *„Nie jesteś w sieci domowej":*
najpierw sparuj urządzenie raz, będąc w domu.

---

## 10. Urządzenia na tym komputerze

Strona **Urządzenia tego komputera** pokazuje po jednej karcie dla każdego sparowanego laptopa. To tutaj sprawdzisz, co
dany laptop robi, i możesz go ograniczyć.

[screenshot: Urządzenia na tym komputerze z dwiema kartami urządzeń]

### Co pokazuje karta

- Status (Online, Bezczynne, Offline), trasa (Sieć domowa lub Przekaźnik (poza domem)) i kiedy był widziany ostatnio.
- Co jest teraz uruchomione i co czeka w kolejce.
- Dzisiejsze żądania i tokeny z 7-dniowym wykresem słupkowym, w podziale na aplikacje.
- Model w użyciu, kto go załadował, prędkość w tokenach na sekundę i czas do pierwszego bajtu.

### Elementy sterowania

| Element sterowania | Co robi |
|---|---|
| Wstrzymaj / Wznów | Wstrzymuje całe urządzenie albo jedną z jego aplikacji. Laptop dostaje jednoznaczną odpowiedź „wstrzymano" i używa własnego zapasowego rozwiązania, jeśli je ustawiłeś. |
| Zmień nazwę | Zmienia nazwę wyświetlaną dla urządzenia |
| Limity | Priorytet, limity dzienne, ciche godziny i dozwolone modele (poniżej) |
| Sterowanie modelem (przełącznik) | Pozwala temu urządzeniu ładować i wyładowywać modele. Zobacz [sekcja 11](#11-sterowanie-modelem-i-dwa-modele-naraz) |
| Odbierz | Wyładowuje model, który załadowało to urządzenie. Wraca wybór tego komputera. Plik modelu nie jest ruszany. |
| Zapomnij | Usuwa urządzenie. Dostęp zostaje natychmiast odebrany, a historia jego użycia jest usuwana. Modele nie są ruszane. |

**Limity** (pod przyciskiem **Limity** na karcie, a potem **Zapisz**):

- **Taki sam priorytet jak aplikacje tego komputera.** Wył. (domyślnie): aplikacje tego komputera mają pierwszeństwo. Wł.:
  urządzenie czeka w tej samej kolejce.
- **Żądania dziennie** i **Tokeny dziennie.** Domyślnie: bez limitu. Gdy limit się wyczerpie, urządzenie dostaje informację,
  żeby wrócić po północy na tym komputerze.
- **Ciche godziny**, z **Od** i **Do** (czas tego komputera). Urządzenie nie dostaje odpowiedzi między tymi godzinami.
  Domyślnie: wył.
- **Modele, których może używać to urządzenie.** Domyślnie: wszystkie modele.

### Tryb gry

Na górze strony. **Domyślnie: wył.** Gdy jest włączony, urządzenia inne dostają informację, że ten komputer jest zajęty,
gdy grasz, więc gry zachowują kartę graficzną. Ten komputer liczy się jako „grający", gdy Windows zgłasza grę na pełnym
ekranie albo gdy inny program obciąża silnik 3D karty graficznej w 40% lub więcej przez około 10 sekund, więc liczą się
też gry w oknie i w trybie pełnoekranowym bez ramki. Przestaje liczyć około 30 sekund po zakończeniu obciążenia. Jeśli
liczniki grafiki nie są dostępne na twoim komputerze, używana jest tylko kontrola pełnego ekranu. Wtedy laptop korzysta z
zapasowego rozwiązania tak, jak ustawiono w jego własnych ustawieniach.

### Alerty

Powiadomienie Windows pojawia się, gdy nowe urządzenie się paruje oraz gdy urządzenie łączy się przez przekaźnik spoza
domu. Wyłącz je w **Ustawienia > Powiadomienia > Urządzenie paruje się lub łączy spoza domu**.

### Dane

Liczby zużycia to tylko liczniki (liczba żądań i tokenów na aplikację dziennie, przechowywane przez 7 dni). Treść promptów ani odpowiedzi nie jest zapisywana.
**Zapomnij** usuwa plik zużycia tego urządzenia i nic więcej.

---

## 11. Sterowanie modelem i dwa modele naraz

Domyślnie sparowany laptop korzysta z tego modelu, który ma załadowany ten komputer. Możesz dać urządzeniu więcej.

### Sterowanie modelem

**Ustawienia > Inne urządzenia**, w wierszu urządzenia: **Sterowanie modelem** (domyślnie: Wył.). Gdy jest włączone, laptop może:
- załadować i wyładować zainstalowane modele na tym komputerze,
- wybrać, gdzie model działa (Automatycznie, Karta graficzna, Pamięć systemowa lub Tylko procesor),
- wybrać, z którego modeli tego komputera korzysta każda z jego własnych aplikacji.

Nigdy nie może pobierać, usuwać, sprawdzać ani importować modeli, zmieniać ustawień ani dotykać twoich plików — z uprawnieniem i bez niego.
Wyłączysz je — kolejne wywołanie z urządzenia zostanie odrzucone. Usunięcie urządzenia usuwa uprawnienie, a ponowne parowanie go nie
przywraca.

Komputer pokazuje, kto co załadował: „Załadowano przez <urządzenie>: <model> (karta graficzna)". **Odbierz** (na karcie i w Ustawieniach)
wyładowuje model, który załadowało urządzenie. Własny wybór tego komputera wraca i ładuje się przy następnym żądaniu.

### Dwa modele naraz

Dzięki Sterowaniu modelem laptop może utrzymać na tym komputerze drugi model, na przykład jeden na karcie graficznej, a drugi w
pamięci systemowej.
- Twój własny model zostaje w pierwszym slocie. Model urządzenia trafia do drugiego slotu, więc urządzenie nigdy nie wypycha twojego
  modelu, żeby dostać swój.
- Każdy slot ma własną kolejkę, więc dwa modele mogą odpowiadać w tym samym czasie. Żądanie, które wskazuje drugi model, trafia do niego;
  wszystko inne trafia do twojego.
- Przed załadowaniem host sprawdza, co drugi slot już zużywa, i liczy to z twoimi limitami. Drugi model, który się nie mieści, zostaje
  odrzucony („za mało pamięci"). Nic nie jest zatrzymywane po cichu.
- Twoje własne decyzje zawsze wygrywają. Jeśli wybierzesz inny model, wyładowasz któryś albo twój model potrzebuje pamięci, model
  urządzenia zostaje zatrzymany, a urządzenie dostaje o tym wiadomość.
- Drugiego modelu urządzenia nie utrzymuje się w pamięci w nieskończoność; wyładowuje się jak każdy inny, gdy nie jest używany.
- **Tylko procesor** uruchamia model bez warstw graficznych, używając około połowy procesora, na przykład model pomocniczy na
  procesorze, podczas gdy inny korzysta z karty graficznej.

[screenshot: Strona Modele z dwoma modelami załadowanymi przez różnych właścicieli]

### Urządzenia mogą zastępować modele

**Ustawienia > Inne urządzenia > Urządzenia mogą zastępować modele** (domyślnie: Wył.). Wył.: urządzenie nie może wyładować modelu, z którego
korzystają twoje aplikacje. Wł.: może, a twoje aplikacje ładują swój model ponownie przy następnym żądaniu. Przy dwóch urządzeniach to, które
załaduje pierwsze, zachowuje swój model.

---

## 12. Korzystanie z komputera domowego z laptopa (tryb klienta)

Tryb klienta sprawia, że Portal AI Host na laptopie korzysta z AI innego komputera, zamiast uruchamiać model samodzielnie. Aplikacje na
laptopie działają jak wcześniej.

### Konfiguracja

1. Na komputerze domowym włącz **Pozwól innym urządzeniom korzystać z AI tego komputera** i naciśnij **Sparuj urządzenie** ([sekcja 9](#9-pozwalanie-innym-urządzeniom-korzystać-z-tego-komputera)). Naciśnij **Kopiuj link** i wyślij ten link na laptopa.
2. Na laptopie otwórz **Ustawienia > Komputer domowy** (lub wybierz **Użyj mojego komputera domowego** w oknie powitalnym).
3. W sekcji **Gdzie działa AI** wybierz **Użyj mojego komputera domowego**. Otworzy się okno **Użyj mojego komputera domowego**. Wklej link przyciskiem **Wklej link**, naciśnij **Dalej**, sprawdź nazwę komputera i odcisk palca, a następnie **Sparuj**. Nadaj nazwę laptopowi.
4. Strona główna pokazuje teraz nazwę komputera i status: **Połączono - sieć domowa**, **Połączono - przez przekaźnik**, **Łączenie...** lub **Brak dostępu**.

[screenshot: okno parowania na laptopie]

### Ustawienia (Ustawienia > Komputer domowy)

| Ustawienie | Wybory | Domyślnie |
|---|---|---|
| Gdzie działa AI | Ten komputer / Użyj mojego komputera domowego | Ten komputer |
| Gdy komputer domowy jest nieosiągalny | **Brak** (aplikacje korzystają ze swojego wbudowanego AI) / **Użyj modelu tego laptopa** (ładuje się na żądanie) | Brak |
| Połączenie poza domem | **Automatycznie** / **Ręcznie** (wtedy przełącznik **Użyj przekaźnika** dotyczy tylko tej sesji i resetuje się po zamknięciu aplikacji) | Automatycznie |

- Za pierwszym razem, gdy komputer domowy jest nieosiągalny, zostaniesz jednorazowo zapytany, co robić; możesz to zmienić tutaj w każdej chwili.
- **Sparuj komputer** paruje ponownie; **Rozparuj** zapomina komputer (modele i pobrane pliki zostają bez zmian); **Zmień komputer** (na karcie Strona główna) otwiera te ustawienia; **Uruchamiaj AI tutaj** (na karcie Strona główna) wychodzi z trybu klienta i zachowuje zapisane parowanie.
- Gdy komputer domowy udzielił Sterowania modelem, pojawia się **Modele na <nazwa komputera>** z przyciskami Załaduj, Wyładuj i przyciskami umieszczania, a także **Model komputera dla każdej aplikacji**. Bez tego strona pokazuje komunikat „Poproś właściciela <nazwa komputera> o włączenie Sterowania modelem dla tego laptopa”.
- Laptop w trybie klienta nie przyjmuje połączeń od innych urządzeń i nie może służyć jako przekaźnik do komputera domowego.

### Co dzieje się z modelami tego laptopa

Po wejściu w tryb klienta załadowany model na laptopie jest wyładowywany, aby zwolnić pamięć. Pliki modeli, pobrane pliki i folder z modelami
pozostają nietknięte. Po wyjściu model ładuje się ponownie, gdy tylko o to poprosisz.

### Rozwiązywanie problemów

- **Brak dostępu:** sprawdź, czy komputer w domu jest włączony i znajduje się w tej samej sieci albo włącz relay.
- **„Ten laptop został usunięty z komputera”:** usunął go komputer domowy. Wybierz **Sparuj ponownie**.
- **„Tożsamość <PC> uległa zmianie”:** certyfikat komputera nie zgadza się już z tym, co zapisał laptop. Jeśli się tego
  nie spodziewałeś, nie paruj ponownie. W przeciwnym razie rozparuj, a potem sparuj ponownie.
- **Parowanie z zewnątrz nie działa:** najpierw sparuj raz w domu; link parujący musi wskazywać na adres z twojej sieci domowej.
- **Wstrzymano, ciche godziny, uruchomiona gra lub wyczerpany dzienny limit:** komputer podaje laptopowi powód; laptop korzysta z rozwiązania zapasowego.

**Gdzie to jest przechowywane:** laptop trzyma dane parowania w folderze danych hosta, w `client\`. Klucz urządzenia i tokeny
są chronione dla twojego użytkownika systemu Windows. Opcja **Rozparuj** je usuwa. Kopie zapasowe tego folderu nie dadzą się przywrócić na innym koncie użytkownika Windows.

---

## 13. Poza domem: przekaźnik i klucz dostępu do przekaźnika

Przekaźnik pozwala sparzonemu urządzeniu dotrzeć do twojego komputera z dowolnego miejsca. **Ustawienia > Inne urządzenia > Używaj tego komputera także poza
domem.**

- Twój komputer łączy się z niewielką usługą przekaźnika. Przekaźnik przekazuje tylko zaszyfrowane bajty, których nie potrafi odczytać, i nie przechowuje
  żadnej treści. Każde urządzenie nadal musi być sparowane, a każde żądanie jest podpisywane.
- Wiersz statusu pokazuje **Dostępny poza domem**, **Tylko sieć domowa**, **Łączenie z przekaźnikiem...** albo **Nie można połączyć się z
  przekaźnikiem**.
- Działa na zwykłym porcie internetowym, więc w większości sieci biurowych jest on dozwolony.
- **Urządzenia firmowe:** treści służbowe trafią do twojego prywatnego komputera. Najpierw sprawdź zasady u pracodawcy.

### Klucz dostępu do przekaźnika

**Ustawienia > Inne urządzenia > Klucz dostępu do przekaźnika** (domyślnie: wyłączone). Gdy jest włączony, tylko urządzenia sparowane kluczem umieszczonym w kodzie
parowania mogą korzystać z tego komputera przez przekaźnik, co blokuje obcym osobom możliwość zużywania limitów przekaźnika dla twojego komputera.

- Włącz go **przed parowaniem**. Urządzenia sparowane wcześniej muszą zostać sparowane ponownie, żeby korzystać z przekaźnika (sieć domowa działa dalej).
- **Nowy klucz** tworzy świeży klucz po potwierdzeniu. Każde sparowane urządzenie musi zostać sparowane ponownie, żeby korzystać z przekaźnika; w domu nic się
  nie zmienia. Usunięcie urządzenia nie zmienia klucza, więc użyj opcji **Nowy klucz** po usunięciu urządzenia, któremu nie ufasz.
- Jeśli pliku klucza nie da się użyć, przekaźnik pozostaje wyłączony zamiast otwarty, a sieć domowa działa dalej. Uszkodzony plik klucza jest odkładany na bok
  pod nazwą z końcówką `.bad` i nigdy nie jest nadpisywany.
- Jeśli przełącznik nie chce zostać włączony, usługa przekaźnika może wymagać aktualizacji po swojej stronie. Wyłącz przełącznik jeszcze raz.

**Limity:** przekaźnik ogranicza, jak szybko i ile danych urządzenie może wysyłać, więc jedno urządzenie nie zaleje usługi. Zwykłe użytkowanie jest daleko
poniżej tych limitów.

---

## 14. Prywatność i raporty o awariach

- **Żadnej analityki ani śledzenia użycia.** Z Twojego komputera może wyjść tylko raport o awarii, i to wyłącznie wtedy,
  gdy go włączysz.
- **Twój tekst zostaje na Twoich maszynach.** Prompty i odpowiedzi nigdy nie są zapisywane ani logowane przez hosta.
  Logi zawierają tylko liczby, czasy trwania i stany.
- **Raporty o awariach są włączone domyślnie i możesz je wyłączyć.** Jeśli okno albo host w tle ulegnie awarii, krótki
  raport pomoże nam to naprawić. Wyłączysz to w dowolnym momencie w **Ustawienia > Prywatność > Wysyłaj raporty o
  awariach**; działa się to od razu. Okno powitalne ma tę samą opcję, zaznaczoną domyślnie, zanim cokolwiek zostanie
  wysłane.
  - **Wysyłane:** typ błędu i miejsce, w którym do niego doszło (nazwy funkcji i modułów), wersje aplikacji i Windows,
    czy jest to wersja z Microsoft Store, oraz czy raport pochodzi z okna, czy od hosta.
  - **Nigdy wysyłane:** prompty lub odpowiedzi, wszystko, co wpisujesz, nazwy plików i ścieżki folderów, nazwę
    komputera lub użytkownika, to, które aplikacje korzystają z hosta, oraz Twój adres IP. Tekst błędu jest odrzucany.
  - **Przechowywane przez 90 dni**, a potem usuwane.
  - **Co jest wysyłane** (Ustawienia > Prywatność) otwiera stronę z polityką prywatności.
- **Wszystko jest szyfrowane**, gdy opuszcza ten komputer w drodze do innego Twojego urządzenia.
- **Polityka prywatności:** O programie > **Polityka prywatności**.
- Pytania albo prośba o usunięcie raportu: mindthaapp@gmail.com.

[screenshot: Ustawienia > Prywatność z przełącznikiem raportów o awariach]

---

## 15. Gdzie są przechowywane Twoje dane, kopia zapasowa i usuwanie

Wszystko znajduje się we własnym folderze danych aplikacji. Otworzysz go za pomocą **O programie > Otwórz folder danych**.

| Co | Gdzie (w folderze danych) | Kopia zapasowa? |
|---|---|---|
| Pobrane modele | `models\` albo `Portal AI Host Models\` w folderze wybranym w Ustawieniach | Opcjonalne. Możesz je pobrać ponownie. Zajmują dużo miejsca. |
| Ustawienia | `settings.json` | Tak |
| Dozwolone aplikacje i ich tokeny | Magazyn aplikacji hosta | Nie da się przenieść (chronione dla Twojego użytkownika Windows) |
| Sparowane urządzenia, limity, statystyki użycia | Magazyn urządzeń hosta i jeden mały plik statystyk dla każdego urządzenia | Nie da się przenieść |
| Parowanie laptopa (tryb klienta) | `client\` | Nie da się przenieść. Sparuj ponownie na nowym komputerze. |
| Logi | `logs\` (rotowane, z limitem 10 MB) | Nie |
| Plik wykrywania dla aplikacji | `discovery\host.json` | Nie |

**Kopia zapasowa:** zamknij Portal AI Host, a potem skopiuj folder danych. Ustawienia i modele przywrócisz, kopiując je z powrotem. Uprawnienia
aplikacji, parowania urządzeń i tokeny są chronione dla Twojego użytkownika Windows i Twojego komputera, więc na nowym komputerze ponownie
zezwolisz aplikacjom i sparujesz urządzenia.

**Usunięcie:**
- *Pojedynczy model:* **Modele > Usuń**. Usuwane są tylko pliki, które pobrał host.
- *Śmieci:* **Modele > Zwolnij miejsce**.
- *Urządzenie:* **Zapomnij** (Urządzenia na tym komputerze) albo **Usuń** (Ustawienia).
- *Dostęp aplikacji:* **Usuń dostęp** (Urządzenia i aplikacje).
- *Wszystko:* odinstaluj aplikację. Własny folder na modele, który wybrałeś, zostaje na miejscu; usuń jego folder `Portal AI Host Models`
  samodzielnie, jeśli chcesz się go pozbyć.

Aplikacja nigdy nie usuwa niczego, czego sama nie utworzyła, nigdy nie nadpisuje Twoich plików, a model dodany przez Ciebie jest usuwany tylko
jako kopia hosta (Twój oryginalny plik pozostaje nietknięty).

---

## HomeLab: czy moje domowe usługi działają?

Karta HomeLab to tablica statusów tylko do odczytu dla serwerów i urządzeń, które masz w domu, na przykład serwera multimediów lub NAS-a. Sprawdza ona tylko, czy każde z nich odpowiada. Nigdy niczego na nich nie uruchamia, nie zatrzymuje ani nie zmienia.

- **Dodaj usługę** przyjmuje nazwę, opcjonalną grupę, rodzaj sprawdzania i adres. Sprawdzenie strony wymaga adresu http:// lub https://. Sprawdzenie portu wymaga portu. Sprawdzenie pingiem, jeśli ping jest zablokowany, przechodzi na port.
- Każda karta pokazuje kropkę i słowo (Działa, Wolno, Nie odpowiada, Wstrzymano, Jeszcze nie sprawdzono). Najedź kursorem na kartę, żeby zobaczyć czas odpowiedzi i kiedy ostatnio działała. Naciśnij Enter na karcie, żeby ją edytować, Delete, żeby ją usunąć (najpierw zostaniesz o to zapytany), Alt+Up i Alt+Down, żeby ją przesunąć.
- Usługi są sprawdzane mniej więcej raz na minutę, po kilka na raz, z limitem 5 sekund. Usługa zmienia status na „Nie odpowiada" po dwóch nieudanych sprawdzeniach z rzędu. Otrzymujesz jedno powiadomienie na każdą awarię, a sprawdzanie jest wstrzymywane, gdy działa gra lub aplikacja na pełnym ekranie.
- Domyślnie akceptowane są tylko adresy z twojej domowej sieci. W przypadku adresu publicznego zaznacz „Ten adres jest poza moim domem".
- Lista jest przechowywana w pliku homelab.json w folderze z danymi hosta. Nigdy nie zawiera haseł ani tokenów; plik, który je zawiera, nie jest odczytywany, a karta o tym informuje.

## 16. Skróty klawiszowe

| Klawisze | Działanie |
|---|---|
| Ctrl+1 | Strona główna |
| Ctrl+2 | Modele |
| Ctrl+3 | Urządzenia i aplikacje |
| Ctrl+4 | Urządzenia tego komputera |
| Ctrl+5 | Wypróbuj |
| Ctrl+, | Ustawienia |
| F1 | O programie |
| Ctrl+Enter | Zapytaj, na ekranie Wypróbuj |
| Esc | Zamknij okno Co nowego lub okno dialogowe |

Lista jest też dostępna w menu aplikacji > **Skróty klawiszowe**.

Wygląd: **Ustawienia > Wygląd** pozwala wybrać Motyw (domyślnie: ustawienie z systemu Windows), Materiał okna (Mica), Narożniki
(Zaokrąglone), Gęstość (Standardowa), Rozmiar tekstu (Normalny) i Ruch (Zgodnie z systemem Windows). Tryb wysokiego kontrastu w systemie Windows zawsze używa
jednolitych kolorów systemowych.

---

## 17. Rozwiązywanie problemów i FAQ

**Host mówi, że nie działa.** Naciśnij **Uruchom Portal AI Host** na karcie Strona główna. Jeśli się nie uruchomi, zrestartuj komputer, a
jeśli to nie pomoże – zainstaluj go ponownie z Microsoft Store.

**"Inny użytkownik Windows w tym komputerze już uruchomił Portal AI Host."** Poproś tego użytkownika, żeby to zamknął, albo zaloguj się na jego konto.

**Odpowiedzi idą wolno.** Zobacz sekcję 7. Model, który jest za duży dla pamięci karty graficznej, działa częściowo na procesorze.

**Aplikacja mówi, że AI jest niedostępne.** Sprawdź, czy aplikacja jest dozwolona (Urządzenia i aplikacje), czy nie jest wstrzymana oraz czy model
jest zainstalowany i nie za duży dla tego komputera.

**Pierwsza odpowiedź jest wolna, kolejne szybkie.** Model odpoczywał. Wczytuje się przy pierwszym zapytaniu. Wybierz **Zachowaj model załadowany**
w Ustawienia > Ogólne, żeby tego uniknąć.

**Czy moje dane są gdzieś wysyłane?** Nie. Prompty i odpowiedzi zostają na twoich urządzeniach. Mogą je opuścić tylko raporty o awariach (sekcja 14),
a możesz je wyłączyć.

**Czy mogę z niego korzystać bez internetu?** Tak, ale tylko po pobraniu modelu.

**Czy to coś kosztuje?** Nie.

**Jaki model wybrać?** Ten zalecany. Wybierz mniejszy, jeśli komputer działa ci wolno, i większy, jeśli chcesz lepszych odpowiedzi
i masz wystarczająco pamięci.

**Czy pobieranie utknęło na "Sprawdzanie pobierania"?** Poczekaj. Duże pliki sprawdzają się przez chwilę.

**Parowanie pokazuje "za dużo urządzeń".** Limit to 16 urządzeń. Usuń jedno.

**Gdzie jest ikona w zasobniku systemowym?** Kliknij strzałkę obok zegara, żeby pokazać ukryte ikony.

Jeśli nadal masz problem, użyj opcji **O programie > Kopiuj wersję**, a potem napisz na mindthaapp@gmail.com i wklej numer wersji do
wiadomości.

---

## 18. Zaplanowane na później

To rzeczy w planach, których dziś jeszcze nie ma w aplikacji.

- **Kategorie modeli na stronie Modele:** pogrupowane według zadania (czat i pisanie, kodowanie, rozumowanie, widzenie, embeddings, mowa)
  z filtrami i wyszukiwaniem.
- **Wybór tego, który model odpowiada**, a także modele, które proszą się nawzajem o pomoc, w AI Portal.
- **Wersja na macOS.**

---

## 19. Wsparcie

- **Opinie i pomysły:** O programie > **Wyślij opinię lub zaproponuj pomysł**.
- **Pytania o wsparcie i prywatność:** mindthaapp@gmail.com.
- **Wersja:** znajdziesz ją w sekcji O programie, a **Kopiuj wersję** umieszcza ją w schowku, żebyś mógł ją wkleić do wiadomości.
- **Licencje:** Portal AI Host zawiera llama.cpp (licencja MIT), który uruchamia modele na twoim komputerze. Modele
  pobierane są na własnych licencjach (Apache 2.0 lub MIT). Szczegóły znajdziesz w sekcji O programie.
