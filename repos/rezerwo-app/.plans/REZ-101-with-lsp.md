# REZ-101: Tygodniowa liczba rezerwacji sal (wersja zweryfikowana z kodem przez LSP)

Status: oryginalny `.plans/REZ-101.md` sprawdzony z kodem w `api/`. Oryginał pozostaje bez zmian.
Symbole C# sprawdzone przez LSP: `csharp-ls` 0.28.0 w Claude Code oraz `csharp-definition` w kontenerze Docker `dotnet` (tam, gdzie lokalnemu serwerowi brakuje pakietów NuGet). Pozostałe fakty pochodzą z czytania kodu. Nie uruchamiałem testów ani `./check.sh`.

## Cel i zakres

Zwracaj `weekly_booking_count` (liczba całkowita) dla każdej aktywnej sali z `GET /rooms`, w typie `Room`. Sala bez pasujących rezerwacji ma `0`. Filtry `officeId` i `equipment` (bez rozróżniania wielkości liter) działają jak dotąd.
Poza zakresem: `AdminRoomsController`, `GET /rooms/{id}/availability`, UI, wykresy, eksporty, inne tygodnie.

## Reguła tygodnia (bez zmian względem oryginału)

Tydzień finansowy biura: od poniedziałku 06:00 czasu lokalnego biura (włącznie) do następnego poniedziałku 06:00 (wyłącznie), strefa każdego biura osobno. Liczymy rezerwacje `status='confirmed'` po `starts_at_utc`.
Źródło: OpenWiki, wiki `workshop`, `openwiki/week-policy.md`, nagłówek „Finance week".

## Co potwierdził LSP

| Symbol | Wynik | Wniosek dla planu |
|---|---|---|
| `FinanceWeek.LocalDay` | `DateOnly LocalDay(DateTimeOffset instant, TimeZoneInfo zone)` | zwraca `DateOnly` |
| `FinanceWeek.FollowingMidnightUtc` | `DateTimeOffset FollowingMidnightUtc(DateOnly day, TimeZoneInfo zone)` | przyjmuje `DateOnly` |
| `FinanceWeek.Bounds` | `(DateTime, DateTime) Bounds(DateOnly date, TimeZoneInfo zone)` (lista metod z LSP, typ i zachowanie z uruchomienia w kontenerze) | zwraca obie granice tygodnia 06:00 → 06:00 w czasie lokalnym (`Unspecified`); nigdzie nieużywana |
| Użycia `FinanceWeek` w aplikacji | tylko `RoomsController.cs:61` (`LocalDay`) i `:62` (`FollowingMidnightUtc`), obie w `Availability` | `List` go dziś nie używa |
| Użycia `Room` | `RoomModels.cs:3` (definicja), `RoomsController.cs:14` (typ zwracany `List`), `:35` (konstruktor) | dodanie pola nie dotyka innych tras |
| `RoomsController` | metody `List(int? officeId, string? equipment)` i `Availability(int id, DateOnly date)`; `RoomRow` w tym samym pliku (`file`) | `RoomRow` można rozszerzyć lokalnie |
| `OccupancyWindow.ForOffice` | użycia tylko w `OccupancyWindow.cs` i `OccupancyWindowTests.cs:13-14` | nie jest podłączone do żadnej trasy |
| `FakeTimeProvider` | metody: `GetUtcNow`, `SetUtcNow`, `Advance`, **`AdjustTime(DateTimeOffset)`**, `SetLocalTimeZone` i wewnętrzne | `AdjustTime` istnieje (patrz ocena kroków) |

Ograniczenia LSP: `goToDefinition` i `workspaceSymbol` nie zaglądają do DLL, a lokalny serwer nie rozwiązuje pakietów testowych (CS0246 dla `FakeTimeProvider`, `WebApplicationFactory`). Ciał metod `FinanceWeek` nie mam.

## Ocena oryginalnych kroków

1. **Pobierz czas z `TimeProvider`** — poprawne. `api/AGENTS.md` tego wymaga, a `RoomsController` nie ma dziś ani `TimeProvider`, ani `Db` poza konstruktorem (`RoomsController(Db db)`). Trzeba go dodać do konstruktora.
2. **Wyznacz poniedziałek 06:00 lokalnie** — poprawne co do reguły, a gotowa metoda istnieje: `FinanceWeek.Bounds(DateOnly, TimeZoneInfo)` zwraca `(DateTime start, DateTime end)` w czasie lokalnym (poniedziałek 06:00 → następny poniedziałek 06:00; sprawdzone uruchomieniem dla Warszawy i Lizbony oraz tygodni ze zmianą czasu). Pułapka: przyjmuje datę, nie chwilę, a `LocalDay` nie uwzględnia godziny 06:00, więc dla poniedziałku przed 06:00 lokalnie trzeba wywołać `Bounds` dla dnia wcześniejszego. `LocalDay` i `FollowingMidnightUtc` (północ doby) oraz `OccupancyWindow.ForOffice` (tydzień od 00:00, potwierdza go `OccupancyWindowTests`) nie nadają się do wyboru tygodnia.
3. **Zamień na UTC (DST)** — poprawne i konieczne: `Bounds` zwraca czas lokalny (`Unspecified`), więc oba końce przelicz **osobno** przez `TimeZoneInfo.ConvertTimeToUtc` (tydzień ma 167–169 godzin). Np. Warszawa, tydzień z 1.12.2026: `2026-11-30T05:00Z` .. `2026-12-07T05:00Z`.
4. **Zlicz po `starts_at_utc`** — poprawne. Daty w SQLite zapisywane są z parametrów `DateTime` UTC (tak samo jak w `BookingService` i `Availability`), więc porównuj z takimi samymi parametrami: `starts_at_utc >= @start AND starts_at_utc < @end`.
5. **Sale bez rezerwacji → 0** — poprawne, ale zapytanie liczące musi to zapewnić: licz osobnym zapytaniem grupującym po `room_id` i brak wiersza zamieniaj na `0`, albo użyj `LEFT JOIN`.
6. **Zmapuj na `Room` w `List`** — poprawne. Dodaj `int weekly_booking_count` na końcu rekordu `Room` (jedyne użycia: `List` i konstruktor w linii 35). Nazwy właściwości są w snake_case, więc JSON da `weekly_booking_count`.

Brakujące w oryginale: `List` musi pobrać strefę biura. Dziś `RoomRow` ma tylko kolumny `rooms`, więc potrzebny jest `JOIN offices o ON o.id = rooms.office_id` i kolumna `o.time_zone`. Filtr `equipment` działa w pamięci po zapytaniu SQL.

## Ocena kryteriów akceptacji

- **`Clock.AdjustTime`** — poprawne. LSP w kontenerze wymienia `AdjustTime(DateTimeOffset)` na `FakeTimeProvider`. Nie sprawdziłem modyfikatora dostępu ani zachowania, więc potwierdź to przy kompilacji testu. Wyjaśnia to też zapis „chwila wcześniejsza niż domyślna", bo domyślny zegar to `2026-12-01T09:00:00Z`.
- **Seed a oczekiwane liczniki** — brakuje w oryginale. `SeedAsync` uruchamia się przy starcie hosta względem zegara z tej chwili. Przy zegarze domyślnym (wtorek 1.12) seed tworzy 20 potwierdzonych rezerwacji na 2–6.12 (9, 11, 13, 15 UTC), po 4 dla sal 1–5 (Warszawa). Wszystkie mieszczą się w tygodniu 30.11 06:00 – 7.12 06:00. Sale 7–9 (Lizbona) mają 0, sala 6 jest nieaktywna i nie występuje w liście. Zmiana zegara przed pierwszym `CreateClient()` przesuwa też daty seedu.
- **Rezerwacje na granicach (05:59, 06:00)** — nie da się ich utworzyć przez `POST /bookings`, bo `BookingService` odrzuca start przed `opens_at` (08:00 lokalnie). Wstaw je bezpośrednio do bazy testowej przez `Db` z DI. Nie czytaj `dev.db` ani `prod.db`.
- **Warszawa i Lizbona** — poprawne. Zimą różnica to godzina: poniedziałek 05:30Z to Warszawa 06:30 i Lizbona 05:30.
- **Pozostałe kryteria** (poniedziałek przed 06:00, rezerwacja nachodząca, anulowana, filtry, tylko `GET /rooms`, dokładne identyfikatory sal) — poprawne, bez uwag.

## Poprawione kroki implementacji

1. `RoomModels.cs`: dodaj `int weekly_booking_count` na końcu `Room`.
2. `RoomsController(Db db, TimeProvider time)`.
3. `List`: dołącz `o.time_zone` (`JOIN offices`), rozszerz `RoomRow`; zachowaj `is_active=1`, `officeId` i filtr `equipment` bez rozróżniania wielkości liter.
4. Dodaj prywatny helper wyliczający `(StartUtc, EndUtc)` dla `(now, TimeZoneInfo)`: data lokalna z `TimeZoneInfo.ConvertTime(now, zone)`, dzień wcześniejszy dla poniedziałku przed 06:00, `FinanceWeek.Bounds(date, zone)`, potem osobne `ConvertTimeToUtc` dla obu końców. Nie używaj `LocalDay` do wyboru tygodnia, `FollowingMidnightUtc` ani `OccupancyWindow`.
5. Dla każdej unikalnej strefy: `SELECT room_id, COUNT(*) FROM bookings WHERE status='confirmed' AND starts_at_utc >= @start AND starts_at_utc < @end AND room_id IN @ids GROUP BY room_id`.
6. Zmapuj wyniki na `Room`; brak wiersza → `0`.
7. Nie zmieniaj `Availability`, `AdminRoomsController` ani `Billing`.

## Zmiany poza `api/`

- `../rezerwo-e2e/tests/api-rooms.spec.ts` sprawdza dokładny zestaw kluczy sali (`Object.keys(room).sort()`), więc po dodaniu pola trzeba dopisać `weekly_booking_count`. To zmiana kontraktu, a nie ukrywanie regresji.
- `web/packages/api-client` mapuje pola jawnie i nowe pole zignoruje; UI jest poza zakresem.

## Otwarte

- Ciał metod `FinanceWeek` nadal nie widziałem (LSP ich nie pokazuje); zachowanie `Bounds` znam z uruchomienia na próbkach dat (Warszawa, Lizbona, tygodnie ze zmianą czasu), nie z kodu. Dodaj testy na granicach, żeby je potwierdzić.
- Dostępność `AdjustTime` (modyfikator, zachowanie przy cofaniu czasu) do potwierdzenia przy kompilacji testu.
- Oczekiwane liczniki z seedu są policzone z kodu, nie zmierzone.
