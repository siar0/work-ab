# REZ-101: Lista zmian w plikach

Ścieżki są podane względem katalogu głównego klonu warsztatowego.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs`

Wstrzyknij `TimeProvider` do `RoomsController`. Pobierz strefę czasową biura przez projekcję `RoomRow`. Dołącz do zapytania `o.time_zone` (`JOIN offices`). Wyznacz granice tygodnia finansowego (poniedziałek 06:00 czasu lokalnego biura, źródło: OpenWiki `openwiki/week-policy.md`, sekcja `finance-week`) przez `FinanceWeek.Bounds(DateOnly date, TimeZoneInfo zone)`, która zwraca `(DateTime, DateTime)` w czasie lokalnym biura (`DateTimeKind.Unspecified`). Jeśli lokalny czas `now` to poniedziałek przed 06:00, wywołaj `Bounds` dla dnia wcześniejszego (`LocalDay` i `Bounds` nie uwzględniają tej godziny). Oba końce zamień osobno na UTC przez `TimeZoneInfo.ConvertTimeToUtc(x, zone)` i porównaj z `starts_at_utc` (`>= start`, `< end`). Nie używaj `LocalDay` do wyboru tygodnia ani `FollowingMidnightUtc` (to północ doby). Zaktualizuj istniejący typ odpowiedzi `Room` zwracany przez `List`.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomModels.cs`

Dodaj `weekly_booking_count` do `Room`. Nie zmieniaj typów używanych przez pozostałe trasy.

## Dodaj `repos/rezerwo-app/api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`

Użyj stałego zegara dla Warszawy i Lizbony. Sprawdź obie granice tygodnia, anulowane rezerwacje, liczniki zerowe i oba filtry sal.
