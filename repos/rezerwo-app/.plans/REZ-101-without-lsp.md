# REZ-101: Tygodniowa liczba rezerwacji sal (wersja zweryfikowana z kodem, bez LSP)

Status: plan sprawdzony z kodem w `api/` (czytanie plików, `grep`, `strings` na DLL; bez LSP i bez uruchamiania testów).
Oryginał `.plans/REZ-101.md` pozostaje bez zmian. Ten plik jest jego poprawioną wersją.
**Korekta po późniejszej weryfikacji:** pierwotna wersja tego pliku (bez LSP) zawierała dwa błędne twierdzenia: że `FinanceWeek` nie nadaje się do reguły i że `Clock.AdjustTime` prawdopodobnie nie istnieje. Punkty 1, 3, 9, krok 4 i sekcję „Otwarte" poprawiłem na podstawie późniejszego sprawdzenia przez LSP (`csharp-ls`, `csharp-definition`) i jednorazowego uruchomienia `FinanceWeek.Bounds` w kontenerze. Pozostałe punkty pochodzą z pierwotnej analizy bez LSP.

## Cel

Zwracaj `weekly_booking_count` (liczba całkowita) dla każdej sali z `GET /rooms`, w typie `Room`.
Sala aktywna bez pasujących rezerwacji ma wynik `0`. Filtry `officeId` i `equipment` (bez rozróżniania wielkości liter) działają jak dotąd.
Poza zakresem: `AdminRoomsController`, `GET /rooms/{id}/availability`, UI, wykresy, eksporty, inne tygodnie.

## Reguła tygodnia

Tydzień finansowy biura: od poniedziałku 06:00 czasu lokalnego biura (włącznie) do następnego poniedziałku 06:00 (wyłącznie), strefa każdego biura osobno. Liczymy rezerwacje `status='confirmed'` po `starts_at_utc`.
Źródło: OpenWiki, wiki `workshop`, `openwiki/week-policy.md`, nagłówek „Finance week".

## Wyniki weryfikacji względem kodu

1. **`LocalDay` i `FollowingMidnightUtc` nie nadają się do wyboru tygodnia, ale `FinanceWeek.Bounds` tak.** Oryginał pisze, że kodu `Rezerwo.Finance.Weeks` nie ma w repozytorium. To nieprecyzyjne: jest binarka `api/lib/Rezerwo.Finance.Weeks.dll` (referencja w `Rezerwo.Api.csproj`). Sygnatury (LSP): `DateOnly LocalDay(DateTimeOffset, TimeZoneInfo)`, `DateTimeOffset FollowingMidnightUtc(DateOnly, TimeZoneInfo)`, `(DateTime, DateTime) Bounds(DateOnly, TimeZoneInfo)`. W `RoomsController.Availability` (`:61-62`) używane są tylko dwie pierwsze, a ich nazwy i zachowanie dotyczą północy doby. `Bounds` (nieużywana w aplikacji) zwraca w uruchomieniu na próbce dat obie granice tygodnia, poniedziałek 06:00 → następny poniedziałek 06:00, w czasie lokalnym (`DateTimeKind.Unspecified`). Ciał metod nie widziałem; zachowanie `Bounds` znam z próbki, więc wymaga potwierdzenia testami granic.
2. **`OccupancyWindow.ForOffice` też nie pasuje.** Istnieje w `Rooms/OccupancyWindow.cs`, ale liczy tydzień od poniedziałku 00:00 lokalnie (potwierdza to `OccupancyWindowTests`, granica 23:00Z dla Warszawy w zimie). Nie używać go ani nie zmieniać (ma własne testy i inny cel).
3. **Granice z `FinanceWeek.Bounds` + osobna konwersja na UTC:** czas lokalny biura = `TimeZoneInfo.ConvertTime(now, zone)`; data lokalna (jeśli lokalnie jest poniedziałek przed 06:00, weź dzień wcześniejszy, bo `Bounds` przyjmuje datę, a nie chwilę); `Bounds(date, zone)` daje początek i koniec w czasie lokalnym, a oba końce przeliczane są na UTC osobno przez `TimeZoneInfo.ConvertTimeToUtc` (tydzień ma 167, 168 lub 169 godzin). Zmiany czasu w Europe/Warsaw i Europe/Lisbon przypadają w niedzielę nad ranem, więc poniedziałek 06:00 nie wpada w lukę ani w dublowaną godzinę. Dla kilku biur z tą samą strefą licz granice raz.
4. **Format czasu w SQLite jest spójny.** `starts_at_utc` jest zapisywany z parametru `DateTime` (UTC), tak samo jak parametry zapytań w `BookingService` i `Availability` (`.UtcDateTime`). Porównuj więc tekstowo z parametrami `DateTime` w UTC, `starts_at_utc >= @start AND starts_at_utc < @end`. Nie wstawiaj własnych stringów ISO.
5. **`List` nie ma dziś `TimeProvider` ani strefy biura.** Zapytanie `RoomRow` pobiera tylko kolumny `rooms`. Trzeba dołączyć strefę (`JOIN offices o ON o.id = rooms.office_id`, kolumna `o.time_zone`) i wstrzyknąć `TimeProvider` (zgodnie z `api/AGENTS.md`). `RoomRow` jest `file sealed record`, więc zmiana jest lokalna dla pliku.
6. **Filtr `equipment` działa w pamięci po zapytaniu SQL.** Licznik policz dla sal, które zostają po filtrze (lub dla wszystkich i potem przefiltruj, wynik ten sam). Zachowaj kolejność i filtr `is_active=1`.
7. **Zmiana `Room` jest bezpieczna dla kodu API.** Typ `Room` jest używany tylko w `RoomsController.List` i `RoomModels.cs` (trafienie w `BillingService` dotyczy tekstu wyjątku). Nowe pole dodaj na końcu rekordu. Nazwy właściwości są literalnie w snake_case, więc JSON da `weekly_booking_count`.
8. **Kontrakt e2e się zmieni.** `../rezerwo-e2e/tests/api-rooms.spec.ts` sprawdza dokładny zestaw kluczy sali (`Object.keys(room).sort()`), więc po dodaniu pola ten test padnie. Trzeba go zaktualizować (to zmiana kontraktu, a nie ukrywanie regresji). `web/packages/api-client` mapuje pola jawnie i dodatkowe pole zignoruje; UI jest poza zakresem.
9. **`Clock.AdjustTime` istnieje.** `ApiFactory.Clock` to `FakeTimeProvider` (`Microsoft.Extensions.Time.Testing`). W repozytorium nie ma wywołań `AdjustTime` ani `SetUtcNow`, ale lista metod z LSP (kontener Docker) wymienia `AdjustTime(DateTimeOffset)`, `SetUtcNow`, `Advance` i `SetLocalTimeZone`. Poprzednia wersja tego punktu uznawała `AdjustTime` za błąd planu, co było nieprawdą. Nie sprawdziłem modyfikatora dostępu ani zachowania przy cofaniu czasu; potwierdź przy kompilacji testu.
10. **Seed w testach ma znaczenie.** `Program.cs` woła `SeedAsync` przy starcie hosta, z `TimeProvider`, w którym jest wtedy zegar. Przy zegarze domyślnym (`2026-12-01T09:00:00Z`, wtorek) seed tworzy 20 potwierdzonych rezerwacji na 2–6 grudnia (godz. 9, 11, 13, 15 UTC), po 4 dla sal 1–5 (Warszawa). Wszystkie mieszczą się w tygodniu 30.11 06:00 – 7.12 06:00 czasu lokalnego. Sale 7–9 (Lizbona) nie mają rezerwacji, a sala 6 jest nieaktywna. Oczekiwane liczniki dla `GET /rooms` przy zegarze domyślnym: sale 1–5 → 4, sale 7–9 → 0, sala 6 nie występuje. Zmiana zegara **przed** pierwszym `CreateClient()` przesuwa też daty seedu; zmiana **po** starcie hosta nie. Zdecyduj świadomie, który wariant testujesz.
11. **Rezerwacji na granicach 05:59 i 06:00 nie da się utworzyć przez `POST /bookings`.** `BookingService` odrzuca start przed `opens_at` (08:00 lokalnie). Rekordy graniczne wstaw bezpośrednio do bazy testowej, przez `Db` z DI (`factory.Services.GetRequiredService<Db>().Open()`); plik bazy w `ApiFactory` jest prywatny i tymczasowy. Nie czytaj `dev.db` ani `prod.db`.

## Kroki implementacji (poprawione)

1. `RoomModels.cs`: dodaj `int weekly_booking_count` na końcu rekordu `Room`.
2. `RoomsController`: zmień na `RoomsController(Db db, TimeProvider time)`.
3. `List`: rozszerz zapytanie o `o.time_zone` (JOIN `offices`), dodaj pole do `RoomRow`; zachowaj `is_active=1`, filtr `officeId` i filtr `equipment` bez rozróżniania wielkości liter.
4. Dodaj prywatną funkcję pomocniczą w `Rooms/`, która dla `(DateTimeOffset now, TimeZoneInfo zone)` zwraca `(DateTime StartUtc, DateTime EndUtc)` wg punktu 3 powyżej (`FinanceWeek.Bounds` + osobne `ConvertTimeToUtc`). Nie używaj `LocalDay` do wyboru tygodnia, `FollowingMidnightUtc` ani `OccupancyWindow`.
5. Dla każdej unikalnej strefy z wyników wyznacz okno i wykonaj jedno zapytanie grupujące: `SELECT room_id, COUNT(*) FROM bookings WHERE status='confirmed' AND starts_at_utc >= @start AND starts_at_utc < @end AND room_id IN @ids GROUP BY room_id` (Dapper rozwija `IN @ids` dla kolekcji).
6. Zmapuj wynik na `Room`; brak wiersza w wyniku oznacza `0`. Zwracaj liczbę całkowitą.
7. Nie zmieniaj `Availability`, `AdminRoomsController` ani `Billing`.

## Testy

Plik `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` (NUnit, jak reszta testów, `ApiFactory`).

- Liczniki z seedu przy zegarze domyślnym: sale 1–5 → 4, sale 7–9 → 0, brak sali 6.
- Warszawa i Lizbona osobno: ustaw zegar tak, by chwila leżała w jednym tygodniu Warszawy i innym Lizbony (godzina różnicy: poniedziałek 05:30Z to Warszawa 06:30, Lizbona 05:30), i sprawdź różne wyniki.
- Granice (rekordy wstawione bezpośrednio do bazy): start w poniedziałek 06:00 lokalnie → wliczony; 05:59 → należy do poprzedniego tygodnia; start na końcu tygodnia (następny poniedziałek 06:00) → niewliczony.
- Poniedziałek przed 06:00 lokalnie: `now` w tej chwili daje poprzedni tydzień.
- Rezerwacja zaczynająca się przed tygodniem i nachodząca na niego → niewliczona. Rezerwacja `cancelled` → niewliczona.
- Tydzień ze zmianą czasu (np. koniec marca / października) — granice w UTC liczone lokalnie, test stałym zegarem.
- Filtry `officeId` i `equipment` (np. `TABLICA` wielkimi literami) nadal działają i zwracają poprawne liczniki.
- Test HTTP czyta JSON (`JsonElement`), bez nowego typu C#. Sprawdź tylko `GET /rooms`: `availability` i `admin/rooms` bez pola.

## Zmiany poza `api/`

- `../rezerwo-e2e/tests/api-rooms.spec.ts`: dopisz `weekly_booking_count` do oczekiwanej listy kluczy.
- `web/packages/api-client`: bez zmian (UI poza zakresem).

## Przed oddaniem

- `./check.sh api` (jeśli jest SDK), a w `rezerwo-e2e` test `api-rooms.spec.ts` po aktualizacji.
- Nie zmieniaj istniejących testów, żeby ukryć regresję. Dozwolona jest tylko aktualizacja kontraktu e2e z pkt. 8.

## Otwarte, do potwierdzenia z kodem lub kompilacją

- Ciał metod `FinanceWeek` nie widziałem; zachowanie `Bounds` znam z uruchomienia na próbce dat (Warszawa, Lizbona, tygodnie ze zmianą czasu), więc testy na granicach są konieczne.
- Dostępność i zachowanie `AdjustTime` (pkt 9) wymagają potwierdzenia przy kompilacji.
- Nie uruchamiałem testów ani `./check.sh`, więc oczekiwane liczniki z pkt 10 są policzone z kodu seedu, a nie zmierzone.
