# REZ-101: mapa wpływu zmiany początku tygodnia

Zakres: `rezerwo-app`, `rezerwo-e2e`, `rezerwo-reports` (kopie wbudowane w ten checkout).
Zmiana, której wpływ badam: tydzień finansowy liczony od poniedziałku 06:00 czasu lokalnego biura (źródło: OpenWiki, wiki `workshop`, `openwiki/week-policy.md`, „Finance week"), zamiast od poniedziałku 00:00 lub od doby kalendarzowej.
Metoda: czytanie kodu i dokumentów oraz `grep` po trzech repozytoriach. Nie uruchamiałem testów, nie czytałem `dev.db`/`prod.db`, nie zmieniałem kodu. Praca bez subagentów.

Legenda: **[U]** ustalenie (widać w kodzie lub dokumencie, podaję plik i linię), **[P]** przypuszczenie (wniosek, którego kodem nie potwierdziłem).

## 1. Najważniejsze ustalenia (skrót)

1. **[U] Sprzeczność definicji tygodnia.** OpenWiki mówi: poniedziałek 06:00. `rezerwo-reports/definicje.md` (sekcje „Week" i „Bookings in a week") mówi: poniedziałek 00:00 do końca niedzieli. Ten sam dokument zastrzega, że inne systemy pokazujące te liczby „should give the same results", a `tickets/REZ-100.md` (Story 1) wymaga, by licznik i raport tygodniowy pokazywały tę samą liczbę. Po wdrożeniu REZ-101 zgodnie z OpenWiki API i raport będą się rozjeżdżać. Wymaga decyzji, która definicja obowiązuje.
2. **[U] Sprzeczność nazwy pola.** `definicje.md` („Field name in other systems") każe nazywać pole w API i eksportach `bookings_in_week`. Plan REZ-101 używa `weekly_booking_count`. Fixture e2e `occupancy-response.ts` też ma `bookings_in_week`.
3. **[U] Okno rozbieżności.** Raport (`raport_tygodniowy.py:20-25`) zmienia tydzień w poniedziałek o 00:00, a REZ-101 o 06:00. W oknie poniedziałek 00:00–06:00 czasu biura API pokaże liczbę za tydzień poprzedni, a raport za nowy, nawet bez żadnej rezerwacji w tym oknie.
4. **[U] Rezerwacje w tym oknie nie powstają zwykłą ścieżką.** `BookingService` odrzuca start przed `opens_at` (08:00 lokalnie), a `context/foundation/zlote-reguly.md` (reguła 3) mówi o godzinach 08:00–20:00. Dane seed startują o 9, 11, 13 i 15 UTC. **[P]** Różnica w samych danych wystąpi więc tylko dla wierszy wstawionych inaczej niż przez API (testy graniczne, ręczne zmiany); tego w `dev.db` nie sprawdzałem.
5. **[U] Kontrakt e2e pęknie na pewno** po dodaniu pola do `GET /rooms`: `rezerwo-e2e/tests/api-rooms.spec.ts:14-22` sprawdza dokładną listę kluczy.
6. **[U] Sąsiedni wymóg spoza pytania o początek tygodnia.** `tickets/REZ-100.md`, reguła 9: licznik widzi tylko office manager tego biura i administrator, „także przy odczycie przez API". `RoomsController` nie ma `[Authorize]`, a `api-rooms.spec.ts` czyta `/rooms` jako `X-User-Id: 1`. Plan REZ-101 tego nie obejmuje. To odrębna kwestia, ale dotyczy tej samej zmiany.

## 2. rezerwo-app

| Plik | Symbol | Skutek zmiany | Status |
|---|---|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs` | `RoomsController.List` (linia 14) | Tu powstaje licznik. Dziś brak `TimeProvider` i strefy biura (zapytanie w liniach 19-22 nie łączy `offices`). Trzeba dodać `JOIN offices`, `TimeProvider` i zapytanie liczące. | [U] |
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs` | `Room` (linia 3) | Nowe pole. Jedyne użycia: `RoomsController.cs:14` i `:35` (LSP), więc inne trasy nie są dotknięte. | [U] |
| `api/lib/Rezerwo.Finance.Weeks.dll` | `FinanceWeek.Bounds(DateOnly, TimeZoneInfo)` | Zwraca `(DateTime, DateTime)` w czasie lokalnym, poniedziałek 06:00 → następny poniedziałek 06:00 (sprawdzone uruchomieniem na próbce dat). Nigdzie dziś nieużywana. Wymaga osobnego `ConvertTimeToUtc` dla obu końców i obsługi poniedziałku przed 06:00. | [U] zachowanie na próbce; ciała metody nie widziałem |
| tamże | `FinanceWeek.LocalDay`, `FollowingMidnightUtc` | Granice doby (północ), nie tygodnia. Używane tylko w `RoomsController.Availability` (`:61-62`). Niezmienione, jeśli `Availability` zostaje bez zmian. | [U] |
| `api/src/Rezerwo.Api/Rooms/OccupancyWindow.cs` | `OccupancyWindow.ForOffice` (linia 5) | Tydzień od poniedziałku **00:00** lokalnie. Brak wywołań w kodzie produkcyjnym; używa go tylko `OccupancyWindowTests.cs:13-14` (granica `2026-12-13T23:00:00Z` dla Warszawy). Rozbieżny z regułą 06:00. Ryzyko: ktoś użyje go zamiast `Bounds`. Zmiana jego logiki złamałaby ten test. | [U] |
| `api/src/Rezerwo.Api/Maintenance/OccupancyCacheKey.cs` | `OccupancyCacheKey.ForOffice` (linia 7) | Klucz tygodnia od `Epoch = 2025-01-06` (poniedziałek), na poziomie daty, czyli granica 00:00. Brak wywołań. Wymóg 4 z REZ-100 (licznik nie starszy niż minuta) sugeruje cache, ale klucz tygodniowy nie wyrazi 06:00. | [U] brak wywołań; [P] że powstanie cache na tym kluczu |
| `api/src/Rezerwo.Api/Billing/BookingExportKey.cs` | `BookingExportKey.Build` (linia 7) | Klucz `office/rok ISO/PNN` z lokalnej daty (tydzień ISO, poniedziałek 00:00). Brak wywołań. Nie zgadza się z 06:00, jeśli klucz ma oznaczać ten sam tydzień. | [U] brak wywołań; [P] zamiar użycia |
| `api/src/Rezerwo.Api/Bookings/RecurrenceSlot.cs` | `NextWeeklyOccurrence` (linia 5) | `AddDays(7)`: nie wyznacza granic tygodnia. Bez wpływu. | [U] |
| `api/src/Rezerwo.Api/Billing/BillingService.cs` | `FindCenters`, `LoadBookings` | Rozliczenie miesięczne po `strftime('%Y-%m', starts_at_utc)`. Bez wpływu. | [U] |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs` | `Availability` (linia 47) | Dostępność dnia; plan zakazuje zmian. Bez wpływu, o ile pozostaje bez zmian. | [U] |
| `api/src/Rezerwo.Api/Rooms/AdminRoomsController.cs` | cały kontroler | Nie używa `Room` (LSP). Bez wpływu. | [U] |
| `api/src/Rezerwo.Api/Infrastructure/SqliteExtensions.cs` | `SeedAsync` | Seed zależy od zegara hosta. Przy zegarze domyślnym (`2026-12-01T09:00Z`) 20 rezerwacji z 2–6.12 daje po 4 sale 1–5 w tygodniu 30.11–7.12. Zmiana zegara przed pierwszym `CreateClient()` przesuwa seed. Dotyczy oczekiwanych liczników w testach. | [U] z kodu seedu; liczników nie mierzyłem |
| `api/tests/Rezerwo.Api.Tests/ApiFactory.cs` | `ApiFactory.Clock` | `FakeTimeProvider`, domyślnie `2026-12-01T09:00:00Z`. `AdjustTime` wymieniony przez LSP; dostępność do potwierdzenia przy kompilacji. | [U] metoda istnieje; [P] dostępność |
| `web/packages/api-client/src/index.ts` | `ApiRoom`, `mapRoom` | Mapuje pola jawnie, więc nowe pole zostanie zignorowane. W `web/` nie ma słów „week", „tydzień" ani `bookings_in` (`grep`). Panel managera z licznikiem to osobne zadanie. | [U] |
| `context/foundation/zlote-reguly.md` | reguła 10 | „Weekly anonymization" to odrębny harmonogram (`MaintenanceController.Anonymize` uruchamiany ręcznie), niezwiązany z tygodniem finansowym. | [U] |

## 3. rezerwo-e2e

Uwaga: `playwright.config.ts` uruchamia projekt `api` (`api-rooms.spec.ts`) tylko gdy ustawiono `REZERWO_API_URL`.

| Plik | Symbol | Skutek zmiany | Status |
|---|---|---|---|
| `tests/api-rooms.spec.ts` | test „GET /rooms zwraca uzgodniony zestaw pól sali" (linie 3-24) | `Object.keys(room).sort()` porównywane z dokładną listą 7 kluczy. Po dodaniu pola test **padnie** i trzeba dopisać `weekly_booking_count` (lub nazwę uzgodnioną w pkt 1.2). To zmiana kontraktu, nie ukrywanie regresji. | [U]; padnie tylko z ustawionym `REZERWO_API_URL` |
| `tests/fixtures/occupancy-response.ts` | `occupancyAt`, `occupancyResponse` | Granica tygodnia w Warszawie o północy (`22:59:59Z` / `23:00:00Z`), pole `bookings_in_week`. Przy regule 06:00 odpowiednikiem byłoby `04:59:59Z`/`05:00:00Z` w poniedziałek (zimą). Żaden spec go nie importuje (`grep` po nazwie pliku i symbolach), więc dziś bez wpływu na wynik testów. | [U] nieużywany; [P] że kiedyś posłuży do testów licznika |
| `tests/fixtures/admin-kpi.json` | `summaryGroups`, `nextGroupAt` | Grupy tygodni ISO (`2026-P52`, `2027-P01`), następna grupa `2027-01-04T00:00:00+01:00` (poniedziałek 00:00). Nieużywany. Zakłada granicę 00:00. | [U] nieużywany |
| `tests/fixtures/finance-csv.ts` | `financeCsv` | Wiersze z datami poniedziałków (`2026-12-07`, `2026-12-14`), `requestedDate` `2026-12-10` → plik `occupancy-2026-12-07.csv`. Granularność dat, bez godziny, więc 06:00 nie da się w niej wyrazić. Nieużywany. | [U] nieużywany |
| `tests/fixtures/dashboard-calendar.ts` | `dashboardCalendar.firstDayOfWeek: 1` | Kalendarz UI zaczyna tydzień w poniedziałek; kosmetyczne, godzina 06:00 go nie dotyczy. Nieużywany. | [U] nieużywany |
| `tests/fixtures/recurring-booking.ts` | `weeklySeries` | Serie co 7 dni (`2026-12-09`, `-16`, `-23`). Bez wpływu. Nieużywany. | [U] |
| `tests/booking.spec.ts`, `tests/admin-rooms.spec.ts`, `tests/support/booking-summary.ts` | — | Brak odniesień do tygodnia w `grep`. `admin-rooms.spec.ts` sprawdza nagłówki i wiersze tabeli sal; zmiana API ich nie dotyka, a UI z licznikiem jest poza zakresem. | [U] brak odniesień; [P] że zmiana UI później je zmieni |

## 4. rezerwo-reports

| Plik | Symbol | Skutek zmiany | Status |
|---|---|---|---|
| `definicje.md` | sekcje „Week", „Bookings in a week", „Field name in other systems" | Definiuje tydzień jako poniedziałek 00:00 → koniec niedzieli. **Sprzeczne** z OpenWiki (06:00). Nazwa pola `bookings_in_week`, a plan używa `weekly_booking_count`. | [U] |
| `raport_tygodniowy.py` | `_week_bounds` (linie 20-25) | `datetime.combine(monday, time.min)`: granica 00:00. Przy przyjęciu reguły 06:00 trzeba by zmienić `time.min` na `time(6, 0)` i obsłużyć poniedziałek przed 06:00 w `rows_for_report` (linia 63: `local_day`). To zmiana reportów, nie REZ-101. | [U] kod; [P] że ma być zmieniony |
| tamże | `rows_for_report` (linie 37-67) | Liczy po `starts_at_utc` i `status='confirmed'` osobno dla strefy biura, tak jak plan. Różni się tylko godziną granicy. | [U] |
| tamże | `rows_as_json` (linia 70) | Pole JSON `bookings_in_week`. Rozbieżne z nazwą z planu. | [U] |
| `tests/test_raport.py` | `test_report_shows_new_week_at_0030_on_monday_office_time` (43-54), `test_boundary_and_dst_week_end_are_local_boundaries` (65-75) | Zakładają granicę poniedziałek 00:00 (`22:59:59Z` vs `23:00:00Z`, `03-29T21:59:59Z`). Gdyby raport przeszedł na 06:00, oba testy trzeba by zmienić (jako zmiana kontraktu, nie ukrycie regresji). Dopóki raport zostaje, są poprawne. | [U] |
| `exports/finance_partition.py` | `partition_key`, `_EPOCH = 2025-01-06` | Partycje co 7 dni od poniedziałku, tylko po dacie (bez godziny), więc 06:00 nie wyrazi. `tests/test_export_contract.py` (7-8) zakłada przełączenie w poniedziałek 13.01.2025. | [U]; [P] że partycja ma pokrywać się z tygodniem finansowym |
| `exports/rolling_activity.py` | `last_week_activity` | Okno kroczące 7 dni względem `now`, a nie tydzień kalendarzowy. Bez wpływu mimo nazwy. | [U] |
| `sql/data_freshness.sql` | `seen_last_week` | `datetime('now', '-7 days')`: okno kroczące. Bez wpływu. | [U] |
| `sql/manager_digest.sql` | `cutoff` (CTE) | Poniedziałek wyznaczany z `:local_today` na poziomie dnia (`booking_day_local >= date_from`), czyli granica 00:00 i brak godziny. | [U] kod |
| `sql/room_history.sql` | `strftime('%Y-P%W', ...)` | Tydzień `%W` (poniedziałek, tydzień 00 przed pierwszym poniedziałkiem), na poziomie dnia; inny niż tydzień ISO z `BookingExportKey`. | [U] |
| `sql/office_utilization.sql` | `date_trunc('week', ... AT TIME ZONE ...)` | Składnia PostgreSQL, tydzień ISO od 00:00. | [U] |
| wszystkie cztery pliki w `sql/` | tabele `room_occupancy_day`, `booking_fact`, `room_source` | Tych tabel **nie ma** w schemacie aplikacji (`db/migrations`: offices, cost_centers, users, rooms, bookings, billing_runs, billing_lines), a `grep` nie znajduje żadnych wywołań tych plików. `rezerwo-reports/AGENTS.md` mówi, że raporty używają tylko schematu SQLite aplikacji. Nie da się ich uruchomić na bazie aplikacji. | [U] brak tabel i wywołań; [P] że są szkicami lub pochodzą z innego źródła |

## 5. Czego nie sprawdziłem

- Wyników testów (żadnych nie uruchamiałem) ani zawartości `dev.db`/`prod.db` (zakaz z `AGENTS.md`), więc nie wiem, czy w danych są rezerwacje w oknie poniedziałek 00:00–06:00.
- Ciał metod `FinanceWeek` (LSP ich nie pokazuje); `Bounds` znam z uruchomienia na próbce dat.
- Czy `playwright` projekt `api` jest uruchamiany w CI (workflow nie czytałem).
- Czy `rezerwo-reports/sql/*` ma jakiegokolwiek odbiorcę poza tym repozytorium.

## 6. Decyzje potrzebne od zespołu (poza zakresem REZ-101)

1. Która definicja tygodnia obowiązuje dla raportu: OpenWiki (06:00) czy `definicje.md` (00:00)? Od odpowiedzi zależy, czy trzeba zmieniać `raport_tygodniowy.py`, jego testy i `definicje.md` w osobnym zadaniu.
2. Nazwa pola w `GET /rooms`: `weekly_booking_count` (plan) czy `bookings_in_week` (`definicje.md`, fixture e2e).
3. Czy REZ-101 ma od razu stosować regułę 9 (dostęp do licznika), czy to osobne zadanie.
