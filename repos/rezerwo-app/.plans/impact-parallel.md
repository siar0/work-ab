# REZ-101: wspólna mapa wpływu (analiza równoległa, trzech podagentów)

Podstawa: plan `.plans/REZ-101-with-lsp.md`. Zmiana: `GET /rooms` zwraca `weekly_booking_count`; tydzień finansowy biura = poniedziałek 06:00 → następny poniedziałek 06:00 czasu lokalnego (OpenWiki, `openwiki/week-policy.md`, „Finance week").
Metoda: trzech podagentów (po jednym na projekt) pracowało równolegle, tylko do odczytu, bez dostępu do wcześniejszej analizy `REZ-101-impact.md`. Ja zebrałem wyniki, sprawdziłem samodzielnie `tests/support/booking-summary.ts` i uzupełniłem to, czego agenci nie mogli sprawdzić (zachowanie `FinanceWeek.Bounds`, wcześniej zweryfikowane uruchomieniem). Nikt nie uruchamiał testów ani nie czytał `*.db`, `.env`, `backup/`.

Legenda: **[U]** ustalenie z kodu, **[P]** przypuszczenie.

## 1. Wnioski przekrojowe

1. **[U] Raport i API rozjadą się.** `rezerwo-reports/definicje.md` („Week", „Bookings in a week") definiuje tydzień od poniedziałku 00:00, a REZ-100 wymaga tej samej liczby w liczniku i raporcie. W oknie poniedziałek 00:00–06:00 czasu biura API pokaże tydzień poprzedni, a raport nowy. Potrzebna decyzja, która definicja obowiązuje. Plan REZ-101 nie wspomina o `rezerwo-reports`.
2. **[U] Konflikt nazwy pola.** `definicje.md` („Field name in other systems") każe nazywać pole w API i eksportach `bookings_in_week` (tak samo jak JSON raportu). Plan używa `weekly_booking_count`. Fixture e2e `occupancy-response.ts` też ma `bookings_in_week`.
3. **[U] Jedyny pewny test do zmiany to `rezerwo-e2e/tests/api-rooms.spec.ts:13-23`** (dokładna lista kluczy). Jest uruchamiany tylko z `REZERWO_API_URL`, więc w domyślnym `npm test` regresji nie wykryje.
4. **[U] Nie ma testu, który pilnowałby kształtu i wartości `/rooms`.** `HttpSmokeTests.cs` sprawdza tylko statusy. Test kontraktu dla nowego pola musi powstać w `rezerwo-app` (wymóg `api/AGENTS.md`).
5. **[U] W aplikacji są trzy rozbieżne definicje „tygodnia"**: `OccupancyWindow` (poniedziałek 00:00), `OccupancyCacheKey` (poniedziałek, data), `FinanceWeek.Bounds` (poniedziałek 06:00). Tylko ostatnia zgadza się z regułą.
6. **[P] Rezerwacje w oknie pon 00:00–06:00 praktycznie nie powstają** (API przyjmuje start od 08:00 lokalnie), więc różnice raport/API wynikają głównie z momentu odczytu, a nie z danych. Dane w `dev.db` nie były sprawdzane.

## 2. rezerwo-app

### Zależności

| Plik | Symbol | Skutek | |
|---|---|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs:3` | `Room` | Dodać pole. Tworzy go tylko `RoomsController.cs:35`. `AdminRoomsController` używa `RoomRequest` i go nie dotyczy. | [U] |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:11,14-45` | `RoomsController(Db)`, `List` | Brak `TimeProvider` i strefy biura. `Program.cs:9` rejestruje `TimeProvider`, więc DI zadziała. Zapytanie (`:17-21`) bez `JOIN offices`. | [U] |
| `RoomsController.cs` (koniec pliku) | `RoomRow` (`file sealed record`) | Trzeba dodać `string time_zone`; Dapper mapuje po nazwie kolumny. | [U] |
| `RoomsController.cs:61-62` | `FinanceWeek.LocalDay`, `FollowingMidnightUtc` (w `Availability`) | Granice doby, nie tygodnia. Bez zmian. | [U] |
| `api/lib/Rezerwo.Finance.Weeks.dll` | `FinanceWeek.Bounds(DateOnly, TimeZoneInfo)` | `(DateTime, DateTime)` w czasie lokalnym (`Unspecified`): pon 06:00 → pon 06:00. Nieużywana dziś. Przyjmuje datę, więc dla poniedziałku przed 06:00 trzeba wziąć dzień wcześniejszy. Oba końce konwertować osobno do UTC. Zachowanie sprawdzone uruchomieniem na próbce dat; ciała metody nie widziałem. | [U] na próbce |
| `api/src/Rezerwo.Api/Rooms/OccupancyWindow.cs:5-13` | `ForOffice` | Poniedziałek 00:00. Używany tylko w `OccupancyWindowTests.cs:13-14`. Nie używać do licznika. | [U] |
| `api/src/Rezerwo.Api/Maintenance/OccupancyCacheKey.cs` | `ForOffice` | Epoka 2025-01-06, poziom daty. Bez wywołań. Ewentualny cache (wymóg 4 REZ-100: nie starszy niż minuta) nie powinien go używać. | [U] brak wywołań; [P] cache |
| `api/src/Rezerwo.Api/Billing/BookingExportKey.cs` | `Build` | Tydzień ISO z lokalnej daty. Bez wywołań. | [U] |
| `api/src/Rezerwo.Api/Infrastructure/Db.cs:10-15` | handlery `DateTimeOffset`, `int` | `COUNT(*)` zwraca `long`; przy odczycie jako `int` użyć bezpiecznej konwersji. | [U] |
| `api/src/Rezerwo.Api/Infrastructure/SqliteExtensions.cs` | `SeedAsync` | Przy zegarze domyślnym (`2026-12-01T09:00Z`): 20 rezerwacji z 2–6.12, po 4 dla sal 1–5; Lizbona 0; sala 6 nieaktywna. Daty z parametrów `DateTime` UTC. Zmiana zegara przed `CreateClient()` przesuwa seed. | [U] z kodu; liczników nie mierzono |
| `api/src/Rezerwo.Api/Bookings/BookingService.cs:41` | walidacja `opens_at` | `POST /bookings` odrzuca start przed 08:00 lokalnie, więc rezerwacje graniczne (05:59/06:00) trzeba wstawić bezpośrednio do bazy testowej przez `Db`. | [U] |
| `web/packages/api-client/src/index.ts:48-54` | `ApiRoom`, `mapRoom` | Jawne mapowanie, nowe pole zostanie zignorowane. Brak słów „week/tydzień" w `web/`. | [U] |
| `web/packages/api-client/src/index.ts:52` | `mapRoom` | Czyta `raw.officeId` (camelCase), podczas gdy API zwraca `office_id`. Istniejąca niespójność, niezwiązana z REZ-101. | [U] |
| `tickets/REZ-100.md` | reguła 9 | Licznik widzi tylko office manager tego biura i admin, także przez API. `RoomsController` nie ma `[Authorize]`, a `api-rooms.spec.ts` czyta `/rooms` jako `X-User-Id: 1`. Plan REZ-101 tego nie obejmuje. | [U] |
| `tickets/REZ-101.md` | wymagania | Nie definiuje „bieżącego tygodnia"; opiera się na zewnętrznym źródle (OpenWiki). | [U] |

### Miejsca wymagające zmian

- `RoomModels.cs`: `int weekly_booking_count` na końcu `Room` (nazwa do potwierdzenia, patrz pkt 1.2).
- `RoomsController.cs`: konstruktor `(Db, TimeProvider)`; `JOIN offices` z `o.time_zone`; `RoomRow.time_zone`; helper `(StartUtc, EndUtc)` przez `FinanceWeek.Bounds` + osobne `ConvertTimeToUtc`; jedno zapytanie grupujące po `room_id` na unikalną strefę (`status='confirmed'`, `starts_at_utc >= @start AND < @end`, parametry `DateTime` UTC); brak wiersza → `0`.
- Nie zmieniać: `Availability`, `AdminRoomsController`, `Billing`, `OccupancyWindow`, `OccupancyCacheKey`, `web/`.
- Nowy `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` (patrz luki poniżej).

### Luki w testach

- **[U]** Brak testu kształtu i wartości `GET /rooms`; `HttpSmokeTests` i `Seeded_http_endpoints_do_not_return_server_errors` przejdą nawet przy błędnym liczniku.
- **[U]** `OccupancyWindowTests` testuje tydzień od 00:00 i nie jest wzorcem dla reguły 06:00.
- **[U]** Kolejność: zmiana zegara przed `CreateClient()` zmienia też dane seedu.
- **[P]** Do pokrycia: granice 05:59/06:00 osobno dla Warszawy i Lizbony, poniedziałek przed 06:00, tydzień ze zmianą czasu (167/169 godzin), rezerwacja nachodząca na granicę, anulowana, nieaktywna sala, filtry `officeId`/`equipment` z licznikiem, sala z zerem.
- **[P]** `FinanceWeek.Bounds` to binarka bez źródeł: jedyną ochroną są testy na granicach.
- Dostępność i zachowanie `FakeTimeProvider.AdjustTime` (cofanie czasu) do potwierdzenia przy kompilacji.

## 3. rezerwo-e2e

### Zależności

| Plik | Symbol | Skutek | |
|---|---|---|---|
| `tests/api-rooms.spec.ts:13-23` | `Object.keys(room).sort()` | Pęknie po dodaniu pola; dopisać nowy klucz na końcu listy (po `office_id`). Zmiana kontraktu, nie ukrywanie regresji. | [U] |
| `playwright.config.ts:24-28` | projekt `api` | Uruchamiany tylko przy `REZERWO_API_URL`. Czy CI ją ustawia, nie wiadomo. | [U]; CI niesprawdzone |
| `tests/booking.spec.ts`, `tests/admin-rooms.spec.ts` | — | Nie zależą od `/rooms` ani tygodnia (dane przykładowe `sampleRooms`, serwery tylko web). `admin-rooms` pęknie dopiero po dodaniu kolumny licznika w UI. | [U] |
| `tests/support/booking-summary.ts:1-6` | `ledgerBucket` | Poniedziałek z samej daty (12:00Z, `(getUTCDay()+6)%7`), bez godziny i strefy. Nieużywany (zweryfikowane). | [U] |
| `tests/fixtures/occupancy-response.ts` | `occupancyAt`, `bookings_in_week` | Granica tygodnia o północy Warszawy (`22:59:59Z`/`23:00:00Z`); nazwa pola z `definicje.md`. Nieużywany. | [U] |
| `tests/fixtures/admin-kpi.json` | `nextGroupAt` | `2027-01-04T00:00:00+01:00` (poniedziałek 00:00), grupy ISO. Nieużywany. | [U] |
| `tests/fixtures/finance-csv.ts`, `dashboard-calendar.ts`, `recurring-booking.ts` | — | Daty poniedziałków, `firstDayOfWeek: 1`, serie co 7 dni; nie wyrażają 06:00. Nieużywane. | [U] |

### Miejsca wymagające zmian

- `tests/api-rooms.spec.ts`: dopisać `weekly_booking_count` (lub uzgodnioną nazwę).
- **[P]** `README.md` (sekcja „API contract") można uzupełnić po angielsku; martwych fixture'ów nie ruszać w ramach REZ-101, ale uzgodnić z regułą 06:00, jeśli ktoś je podłączy.

### Luki w testach

- **[U]** Test kontraktu sprawdza tylko nazwy kluczy: brak asercji typu całkowitego, `>= 0`, zera dla sali bez rezerwacji.
- **[U]** Brak filtrów `officeId`/`equipment` w e2e; brak statusu `cancelled`.
- **[U]** Granice tygodnia i strefy nie nadają się do e2e (Playwright nie steruje zegarem API); właściwe miejsce to testy .NET.
- **[U]** Fixtures wymienione wyżej zakładają północ i mogą wprowadzić w błąd po podłączeniu.
- **[U]** Tryb przykładowy UI (`sampleRooms`) nie ma pola licznika, więc przyszłe UI nie będzie miało testu w tym trybie.

## 4. rezerwo-reports

### Zależności

| Plik | Symbol | Skutek | |
|---|---|---|---|
| `definicje.md:5-11` | „Week", „Bookings in a week" | Granica poniedziałek 00:00: **sprzeczna** z OpenWiki. Pozostałe reguły (po starcie, bez anulowanych, 0 dla pustej sali) zgodne z planem. | [U] |
| `definicje.md:21-23` | „Field name in other systems" | Pole ma się nazywać `bookings_in_week`; plan: `weekly_booking_count`. | [U] |
| `raport_tygodniowy.py:20-25` | `_week_bounds` | `time.min` w strefie biura, `+7 dni`, konwersja do UTC. Różni się od planu tylko godziną (00:00 vs 06:00). | [U] |
| `raport_tygodniowy.py:61-65` | `rows_for_report` | Wybór tygodnia z lokalnej daty. Przy regule 06:00 poniedziałek przed 06:00 powinien wskazywać tydzień poprzedni. | [U] |
| `raport_tygodniowy.py:72` | `rows_as_json` | Klucz `bookings_in_week`, kontrakt z `definicje.md`. | [U] |
| `raport_tygodniowy.py:87-93` | `--tydzien` | Sama data bez godziny jest dwuznaczna przy granicy 06:00. | [U] |
| `README.md:3,14,16` | opis raportu | Zdezaktualizuje się po zmianie reguły. | [U] |
| `exports/finance_partition.py:4-9` | `partition_key` | Partycje 7-dniowe od 2025-01-06, tylko po dacie, więc 06:00 nie wyrazi. Importowany tylko w teście. | [U] |
| `exports/rolling_activity.py:4-5` | `last_week_activity` | Okno kroczące 7 dni. Bez wpływu mimo nazwy. | [U] |
| `sql/manager_digest.sql`, `room_history.sql`, `office_utilization.sql` | tabele `room_occupancy_day`, `booking_fact` | Granica 00:00 (dzień/ISO/`%W`); `office_utilization.sql` w składni PostgreSQL. Tabel nie ma w migracjach aplikacji, brak odwołań. Wpływu nie mają. | [U] brak tabel i odwołań; [P] szkice/zewnętrzne |
| `sql/data_freshness.sql` | `seen_last_week` | Okno kroczące `-7 days`. Bez wpływu. | [U] |

### Miejsca wymagające zmian lub decyzji

- **Decyzja:** która definicja tygodnia obowiązuje dla raportu (06:00 z OpenWiki czy 00:00 z `definicje.md`). Poza zakresem REZ-101, ale blokuje zgodność wymaganą w REZ-100.
- **Decyzja:** nazwa pola (`bookings_in_week` czy `weekly_booking_count`).
- **[P]** Jeśli raport przyjmie 06:00: `definicje.md:5-11`; `_week_bounds` (`time(6, 0)`); `rows_for_report` (poniedziałek przed 06:00 → tydzień poprzedni; ustalić znaczenie `--tydzien`); `README.md`; testy.

### Testy, które pękną przy regule 06:00 (z czytania kodu, nieuruchomione)

- `tests/test_raport.py:43-54` `test_report_shows_new_week_at_0030_on_monday_office_time`: druga asercja da 1 zamiast 2.
- `tests/test_raport.py:65-75` `test_boundary_and_dst_week_end_are_local_boundaries`: obie części dadzą 2 zamiast 1 (koniec tygodnia 14.12 06:00 lokalnie; w marcu pon 06:00 CEST = 04:00Z).
- Przejdą: `test_cancelled_booking_...`, `test_report_uses_starts_not_created_at`, `test_report_without_active_rooms_prints_headers`, `test_json_export_uses_bookings_in_week`, `test_first_batch_after_holiday_rotates_partition`.

### Luki w testach

- **[U]** Brak testów granicy 06:00 (włączny początek tygodnia), Lizbony i różnicy stref, domyślnej ścieżki `now` dla poniedziałku przed 06:00, `--tydzien` z poniedziałkiem, jesiennej zmiany czasu i CLI (`main`).
- **[U]** Brak testu zgodności raport kontra API (REZ-100) oraz nazwy pola.
- **[U]** `counts()` buduje słownik po nazwie sali, więc kolizje nazw między biurami byłyby ukryte.
- **[U]** `sql/` i `exports/rolling_activity.py` bez testów.

## 5. Decyzje potrzebne od zespołu

1. Definicja tygodnia dla raportu: 06:00 (OpenWiki) czy 00:00 (`definicje.md`).
2. Nazwa pola: `weekly_booking_count` czy `bookings_in_week`.
3. Czy reguła 9 (dostęp do licznika przez API) wchodzi do REZ-101.
4. Czy projekt `api` w e2e ma działać w CI (ustawiona `REZERWO_API_URL`).

## 6. Czego nie sprawdzono

- Nie uruchamiano testów ani raportu; przewidywania pękania wynikają z czytania kodu.
- Nie sprawdzano CI, zawartości baz `dev.db`/`prod.db` ani historii gita.
- Ciała metod `FinanceWeek` nie widziano; `Bounds` znana z uruchomienia na próbce dat.
- Nie wiadomo, czy `rezerwo-reports/sql/*` i `exports/*` mają odbiorców poza tym checkoutem.
