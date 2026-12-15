# REZ-101: wpływ zmiany na trzy repozytoria (analiza samodzielna, jeden wątek)

Podstawa: `.plans/REZ-101-with-lsp.md`. Zmiana: `GET /rooms` zwraca `weekly_booking_count`; tydzień finansowy biura = poniedziałek 06:00 → następny poniedziałek 06:00 czasu lokalnego (źródło podane w planie: OpenWiki, `openwiki/week-policy.md`, „Finance week").
Metoda: samodzielne czytanie kodu i `grep` w `rezerwo-app`, `rezerwo-e2e`, `rezerwo-reports`, bez podagentów i bez otwierania wcześniejszych analiz wpływu. W tej sesji LSP i OpenWiki nie były już dostępne, więc fakty o `FinanceWeek` i regule 06:00 biorę z planu (wcześniej zweryfikowane uruchomieniem w kontenerze i odczytem OpenWiki), a resztę sprawdziłem w plikach. Nie uruchamiałem testów, nie czytałem `*.db`, `.env`, `backup/`.

Legenda: **[U]** ustalenie z kodu, **[P]** przypuszczenie.

## 1. Skrót

1. **[U] Tylko jeden istniejący test padnie od razu:** `rezerwo-e2e/tests/api-rooms.spec.ts:13-23` (dokładna lista 7 kluczy). Działa wyłącznie z `REZERWO_API_URL`, więc domyślne `npm test` go pomija.
2. **[U] Raport tygodniowy używa innej granicy tygodnia** (00:00) niż plan (06:00). `rezerwo-reports/definicje.md` mówi wprost, że inne systemy mają dawać te same wyniki. Po zmianie API i raport podadzą różne liczby w oknie poniedziałek 00:00–06:00 czasu biura. To decyzja poza REZ-101.
3. **[U] Nazwa pola jest niespójna:** `definicje.md` wymaga `bookings_in_week`, plan używa `weekly_booking_count`. Tickety `REZ-100.md` i `REZ-101.md` nazwy pola nie podają (`grep`), więc nazwa pochodzi tylko z planu i z `definicje.md`.
4. **[U] W kodzie aplikacji są trzy niezgodne „tygodnie":** `OccupancyWindow` (00:00), `OccupancyCacheKey` (poniedziałek, sama data), `BookingExportKey` (tydzień ISO, sama data). Żaden nie jest użyty w produkcji i żaden nie nadaje się do reguły 06:00.
5. **[U] Brakuje testu kontraktu `/rooms` w testach .NET.** `HttpSmokeTests` sprawdza tylko status 200; nic nie przypilnuje wartości licznika.

## 2. rezerwo-app

### Zależności

| Plik:linia | Symbol | Skutek | |
|---|---|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs:3-11` | `Room` | Tu dochodzi pole (na końcu rekordu). Konstruktor wołany tylko w `RoomsController.cs:35`. | [U] |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:11` | `RoomsController(Db db)` | Brak `TimeProvider`; trzeba dodać parametr. | [U] |
| `RoomsController.cs:20-24` | zapytanie w `List` | Czyta tylko kolumny `rooms`, bez `JOIN offices`, więc nie zna strefy biura. | [U] |
| `RoomsController.cs:25-43` | filtr `equipment` po stronie C# | Filtr działa w pamięci po SQL, więc licznik można policzyć dla sal, które po nim zostają. Kolejność filtrów nie zmienia wyniku. | [U] |
| `RoomsController.cs` (dół pliku) | `RoomRow` (`file`) | Do rozszerzenia o `time_zone`; zmiana lokalna dla pliku. | [U] |
| `RoomsController.cs:61-62` | `FinanceWeek.LocalDay`, `FollowingMidnightUtc` w `Availability` | Granice doby; jedyne użycia biblioteki w aplikacji. Zostają bez zmian. | [U] |
| `api/lib/Rezerwo.Finance.Weeks.dll` (referencja w `Rezerwo.Api.csproj:8-9`) | `FinanceWeek.Bounds(DateOnly, TimeZoneInfo)` | Wg planu zwraca `(DateTime, DateTime)` w czasie lokalnym, pon 06:00 → pon 06:00. Nieużywana. Przyjmuje datę, więc poniedziałek przed 06:00 wymaga wywołania dla dnia wcześniejszego. | [U] wg planu, ciała nie widziałem |
| `api/src/Rezerwo.Api/Rooms/OccupancyWindow.cs:5-12` | `ForOffice` | Poniedziałek 00:00 (`ConvertTime(...).Date`). Poza testem nikt go nie woła. Ryzyko pomyłki przez nazwę „occupancy". | [U] |
| `api/tests/Rezerwo.Api.Tests/OccupancyWindowTests.cs:13-14` | test okna 00:00 | Pilnuje innej reguły; zmiana `OccupancyWindow` by go złamała. Nie jest pokryciem reguły 06:00. | [U] |
| `api/src/Rezerwo.Api/Maintenance/OccupancyCacheKey.cs:7-12` | `ForOffice` | Epoka 2025-01-06, bucket tygodniowy po dacie; bez wywołań. | [U] |
| `api/src/Rezerwo.Api/Billing/BookingExportKey.cs:7-11` | `Build` | Tydzień ISO z daty lokalnej; bez wywołań. | [U] |
| `api/tests/Rezerwo.Api.Tests/HttpSmokeTests.cs:8-45` | smoke i test Lizbony | Wołają `/rooms` i `/rooms?officeId=2` tylko pod kątem statusu i nazwy sali „Tejo". Po zmianie nadal przejdą, więc nie chronią kontraktu. | [U] |
| `api/tests/Rezerwo.Api.Tests/ApiFactory.cs:16-18` | `Clock` | `FakeTimeProvider`, start `2026-12-01T09:00:00Z`. Seed działa względem zegara z chwili startu hosta. | [U] |
| `api/src/Rezerwo.Api/Infrastructure/SqliteExtensions.cs` | `SeedAsync` | Przy zegarze domyślnym 20 potwierdzonych rezerwacji z 2–6.12 (9/11/13/15 UTC), po 4 dla sal 1–5; Lizbona zero; sala 6 nieaktywna. Daty z parametrów `DateTime` UTC. | [U] z kodu; liczników nie mierzyłem |
| `api/src/Rezerwo.Api/Bookings/BookingService.cs` (walidacja godzin) | `opens_at`/`closes_at` | `POST /bookings` odrzuca start przed 08:00 lokalnie; rezerwacji granicznych 05:59/06:00 nie da się utworzyć API. | [U] |
| `web/packages/api-client/src/index.ts:48-54` | `ApiRoom`, `mapRoom` | Jawne mapowanie pól; nowe pole zostanie zignorowane. Brak słów „week/tydzień/bookings_in" w `web/` (`grep`). | [U] |
| `api/src/Rezerwo.Api/Rooms/AdminRoomsController.cs` | cały kontroler | Używa innych typów niż `Room`; bez wpływu. | [U] |
| `api/src/Rezerwo.Api/Billing/BillingService.cs` | `FindCenters`, `LoadBookings` | Rozliczenie miesięczne po `strftime('%Y-%m', starts_at_utc)`; bez wpływu. | [U] |
| `tickets/REZ-100.md` | reguła 9 | Licznik tylko dla office managera tego biura i admina, także w API. `RoomsController` nie ma `[Authorize]`, a test e2e czyta `/rooms` jako `X-User-Id: 1`. Plan REZ-101 tego nie obejmuje. | [U] |

### Miejsca wymagające zmian

- `RoomModels.cs`: `int weekly_booking_count` na końcu `Room` (nazwa do potwierdzenia, pkt 1.3).
- `RoomsController.cs`: `TimeProvider` w konstruktorze; `JOIN offices` z `o.time_zone` i rozszerzone `RoomRow`; prywatny helper `(StartUtc, EndUtc)` przez `FinanceWeek.Bounds` z korektą dla poniedziałku przed 06:00 i osobnym `ConvertTimeToUtc` dla obu końców; jedno zapytanie grupujące po `room_id` na unikalną strefę; brak wiersza → `0`; mapowanie w `new Room(...)`.
- Nie zmieniać: `Availability`, `AdminRoomsController`, `Billing`, `OccupancyWindow`, `OccupancyCacheKey`, `BookingExportKey`.
- Nowy plik testów w `api/tests/Rezerwo.Api.Tests/` (np. `WeeklyRoomCountTests.cs`).
- **[P]** Notatka o regule 06:00 w `context/` lub komentarz przy helperze, żeby nikt nie pomylił go z `OccupancyWindow`.

### Luki w testach

- **[U]** Nic nie sprawdza kształtu ani wartości licznika w `/rooms`. Smoke test przejdzie nawet przy błędnej liczbie.
- **[U]** `OccupancyWindowTests` daje złudzenie pokrycia „tygodnia" (reguła 00:00).
- **[U]** Kolejność ma znaczenie: zmiana zegara przed pierwszym `CreateClient()` przesuwa też dane seedu, po nim zmienia tylko „teraz" w kontrolerze.
- **[P]** Przypadki do dodania: granice 05:59/06:00 osobno dla Warszawy i Lizbony; poniedziałek przed 06:00; tydzień ze zmianą czasu (167/169 h); rezerwacja zaczynająca się przed granicą; anulowana; sala nieaktywna; filtry `officeId`/`equipment` z licznikiem; sala bez rezerwacji → `0` (nie brak pola); sprawdzenie, że `availability` i `admin/rooms` nie dostają pola.
- **[P]** Rezerwacje graniczne trzeba wstawić bezpośrednio do bazy testowej przez `Db` z DI, w formacie `DateTime` UTC jak seed.
- **[P]** `FinanceWeek.Bounds` to binarka bez źródeł; jedyną siatką bezpieczeństwa są testy na granicach.
- Dostępność i zachowanie `FakeTimeProvider.AdjustTime` (cofanie zegara) do potwierdzenia przy kompilacji.

## 3. rezerwo-e2e

Konfiguracja (`playwright.config.ts`): projekty `booking` (`booking.spec.ts`, port 3000), `admin` (`admin-rooms.spec.ts`, port 3001) i `api` (`api-rooms.spec.ts`) tylko gdy ustawiono `REZERWO_API_URL`. Serwery web startują z `../rezerwo-app/web`; API nie jest uruchamiane przez konfigurację.

| Plik:linia | Symbol | Skutek | |
|---|---|---|---|
| `tests/api-rooms.spec.ts:13-23` | `Object.keys(room).sort()` | Padnie po dodaniu pola; dopisać nową nazwę na końcu listy. Zmiana kontraktu, nie ukrywanie regresji. Weryfikuje tylko nazwy kluczy. | [U] |
| `playwright.config.ts` (blok `projects`) | warunek `apiUrl` | Test API działa tylko z `REZERWO_API_URL`; czy CI ją ustawia, nie wiem. | [U]; CI niesprawdzone |
| `tests/booking.spec.ts`, `tests/admin-rooms.spec.ts` | — | Pracują na danych przykładowych z `web`, bez `/rooms` z API i bez pojęcia tygodnia; bez wpływu. Zmieniłyby się dopiero po dodaniu licznika w UI. | [U] |
| `tests/support/booking-summary.ts:1-6` | `ledgerBucket` | Poniedziałek wyznaczany z samej daty (`getUTCDay`), bez godziny i strefy. | [U] nieużywany |
| `tests/fixtures/occupancy-response.ts` | `occupancyAt`, `bookings_in_week` | Granica tygodnia o północy Warszawy (`22:59:59Z`/`23:00:00Z`), nazwa pola z `definicje.md`. | [U] nieużywany |
| `tests/fixtures/admin-kpi.json` | `nextGroupAt` | `2027-01-04T00:00:00+01:00` (poniedziałek 00:00), grupy ISO. | [U] nieużywany |
| `tests/fixtures/finance-csv.ts`, `dashboard-calendar.ts`, `recurring-booking.ts` | — | Daty poniedziałków, `firstDayOfWeek: 1`, serie co 7 dni; żadne nie wyraża godziny 06:00. | [U] nieużywane |

„Nieużywany" oznacza: `grep` po importach w `tests/` nie znalazł żadnego odwołania do plików z `fixtures/` ani `support/`, a `testMatch` wskazuje tylko trzy specyfikacje.

### Miejsca wymagające zmian

- `tests/api-rooms.spec.ts`: dopisać nowy klucz do listy.
- **[P]** Nieużywanych fixtures nie ruszać w ramach REZ-101; zaktualizować, gdy ktoś je podłączy (założenie północy zamiast 06:00).

### Luki w testach

- **[U]** Brak asercji typu i wartości licznika (całkowity, `>= 0`, zero dla pustej sali).
- **[U]** Brak testów filtrów `officeId`/`equipment` oraz statusu `cancelled` na `/rooms`.
- **[U]** Granice tygodnia i strefy nie nadają się do e2e (zegar API nie jest sterowany z Playwrighta); ich miejsce to testy .NET.
- **[U]** Tryb przykładowy UI (`sampleRooms`) nie zawiera licznika, więc przyszłe UI nie będzie miało testu w tym trybie.
- **[U]** Brak testu zgodności licznik–raport (wymóg REZ-100), nigdzie w trzech repozytoriach.

## 4. rezerwo-reports

| Plik:linia | Symbol | Skutek | |
|---|---|---|---|
| `definicje.md:5-11` | „Week", „Bookings in a week" | Granica poniedziałek 00:00; sprzeczna z regułą 06:00. Pozostałe reguły (po starcie, bez anulowanych, zero dla pustej sali) zgodne z planem. | [U] |
| `definicje.md` (sekcja „Field name in other systems") | `bookings_in_week` | Wymaga takiej nazwy w API i eksportach; plan: `weekly_booking_count`. | [U] |
| `raport_tygodniowy.py:20-25` | `_week_bounds` | `time.min` (00:00) w strefie biura, `+7 dni`, konwersja do UTC. Różni się od planu tylko godziną. | [U] |
| `raport_tygodniowy.py:59-65` | `rows_for_report` | Tydzień wybierany z lokalnej daty; poniedziałek 00:00–06:00 trafia do nowego tygodnia, a w planie do poprzedniego. Liczenie po `starts_at_utc`, `status='confirmed'`, `start <= b < end` zgodne z planem. | [U] |
| `raport_tygodniowy.py:72` | `rows_as_json` | Klucz `bookings_in_week`. | [U] |
| `raport_tygodniowy.py` (`--tydzien`) | argument CLI | Sama data bez godziny jest dwuznaczna przy granicy 06:00. | [U] |
| `README.md` | opis raportu | Zdezaktualizuje się po zmianie reguły. | [U] |
| `exports/finance_partition.py` | `partition_key`, `_EPOCH` | Partycje 7-dniowe od 2025-01-06, tylko po dacie; 06:00 nie wyrazi. Używany tylko w teście. | [U] |
| `exports/rolling_activity.py` | `last_week_activity` | Okno kroczące 7 dni; bez wpływu. | [U] |
| `sql/manager_digest.sql`, `room_history.sql`, `office_utilization.sql`, `data_freshness.sql` | tabele `room_occupancy_day`, `booking_fact`, `room_source` | Tych tabel nie ma w schemacie aplikacji (są: `offices`, `cost_centers`, `users`, `rooms`, `bookings`, `billing_runs`, `billing_lines`), a poza samymi plikami SQL nic się do nich nie odwołuje (`grep` po `.py`, `.md`, `.ini`, `.txt`). `office_utilization.sql` ma składnię PostgreSQL. Bez wpływu na wyniki. | [U]; [P] że to szkice lub źródło zewnętrzne |

### Testy w `tests/test_raport.py`, które pękną, gdyby raport przyjął regułę 06:00 (z czytania kodu, nieuruchomione)

- `test_report_shows_new_week_at_0030_on_monday_office_time` (linia 43): druga asercja oczekuje 2, a przy 06:00 byłoby 1, bo 00:30 w poniedziałek należy jeszcze do starego tygodnia. **[U]**
- `test_boundary_and_dst_week_end_are_local_boundaries` (linia 65): rezerwacja `2026-12-13T23:00:00Z` (pon 00:00 lokalnie) wpadnie do tygodnia z 7.12, więc wynik 2 zamiast 1; część marcowa też da 2 zamiast 1 (koniec tygodnia to pon 06:00 CEST = 04:00Z). **[U]**
- Pozostałe pięć testów przejdzie (nie zależą od godziny granicy). **[U]**

### Miejsca wymagające zmian lub decyzji

- **Decyzja:** czy raport ma przejść na regułę 06:00 (OpenWiki) czy zostaje przy 00:00 (`definicje.md`); od tego zależy zgodność wymagana w REZ-100.
- **Decyzja:** nazwa pola (`bookings_in_week` czy `weekly_booking_count`).
- **[P]** Jeśli 06:00: `definicje.md`, `_week_bounds` (`time(6, 0)`), `rows_for_report` (poniedziałek przed 06:00 → tydzień poprzedni), znaczenie `--tydzien`, `README.md`, testy.

### Luki w testach

- **[U]** Brak testu granicy 06:00 (włączny początek tygodnia), drugiego biura (Lizbona), domyślnej ścieżki `now` dla poniedziałku przed 06:00, `--tydzien` z poniedziałkiem, jesiennej zmiany czasu, CLI (`main`).
- **[U]** Brak testu zgodności raport–API.
- **[U]** `counts()` buduje słownik po nazwie sali, więc kolizje nazw między biurami zostałyby ukryte.
- **[U]** `sql/` i `exports/rolling_activity.py` bez testów.

## 5. Decyzje do podjęcia

1. Definicja tygodnia dla raportu: 06:00 czy 00:00.
2. Nazwa pola licznika.
3. Czy reguła 9 (dostęp do licznika przez API) wchodzi do REZ-101.
4. Czy projekt `api` w e2e ma być uruchamiany w CI (`REZERWO_API_URL`).

## 6. Czego nie sprawdziłem

- Nie uruchamiałem testów, raportu ani serwerów; przewidywania pękania wynikają z czytania kodu.
- W tej sesji nie miałem LSP ani OpenWiki: ciał metod `FinanceWeek` nie widziałem, a regułę 06:00 i zachowanie `Bounds` przyjmuję z planu.
- Nie sprawdzałem CI, historii gita ani baz `dev.db`/`prod.db`, więc nie wiem, czy w danych są rezerwacje w oknie pon 00:00–06:00.
- Nie wiem, czy `rezerwo-reports/sql/*` i `exports/*` mają odbiorców poza tym checkoutem.
