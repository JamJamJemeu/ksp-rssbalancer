# RSSBalancer

Mod do **Kerbal Space Program 1.12** do dostrajania silników w grze. Dzięki niemu rakiety z modów robionych pod skalę stockową (np. radzieckie rakiety, Tantares) działają poprawnie w większych układach planet, takich jak **Sol** czy **RSS**. Ma też wzorzec **R-7 / Sojuz** z krzyżem Korolewa.

## Roadmap

![RSSBalancer project roadmap](docs/roadmap.svg)

## Funkcje

Okno otwierane klawiszem **F8**, w VAB/SPH i w locie. Każda zakładka jest podzielona na sekcje w ramkach:

- **Statek** – mnożniki **ISP ×** i **Ciąg ×** dla wszystkich silników naraz („Zastosuj”, „Przywróć oryginał”), Δv i TWR statku, dopasowanie całkowitej Δv do zadanej wartości.
- **Grupy** – osobne mnożniki dla każdej grupy silników oraz **masa pustych zbiorników ×** i **paliwo ×** dla zbiorników tej grupy. Grupa to silniki odpalane i odrzucane w tych samych stage'ach, więc np. boczne bloki są osobno od rdzenia, nawet przy tych samych częściach. Pokazuje czas pracy przed i po zmianie oraz przycisk „Dopasuj czas pracy”; „Cofnij zmiany” wraca do tego, co jest na częściach.
- **Rakiety** – lista wzorców z wyszukiwaniem (✓ = pasuje do rakiety w VAB) i „Sprawdź staging” (porównanie kolejności stage'y z oryginałem, niczego nie zmienia). Wzorce:
  - **Sojuz (R-7)** – wspólne ISP dla bocznych bloków i rdzenia, osobny ciąg dla każdego, dobrane tak, żeby czasy pracy (118 s / 286 s) i TWR na starcie (≈1,35) zgadzały się z oryginałem; opcjonalnie czas pracy III stopnia i sekcja „Zbiorniki”.
  - **Energia / Buran** – bloki A (RD-170) i rdzeń Ц (RD-0120): paliwo, ISP, ciąg i masa konstrukcji jak w locie 1K1 (143 s / 466 s, 262 t / 73 t).
  - **Proton-K** – 3 stopnie: paliwo, ISP, ciąg, konstrukcja jak w oryginale.
  - **wzorce z plików** `PluginData/Rakiety/*.cfg` – dowolna rakieta opisana stopniami.
  Przed obliczeniem ogranicznik ciągu stopni ustawia się na 100 %, po obliczeniu zbiorniki stopni są tankowane do pełna.
- **Misja** – kalkulator Δv potrzebnej na orbitę, do księżyca albo na planetę, liczony z parametrów planet w grze (Sol, RSS, stock). Porównanie z Δv rakiety.
- **Program** – programy lotu z `PluginData/Programs/*.cfg` (kroki z warunkami „when”), lotnisko docelowe i stan wykonania. Program **„Spotkanie na orbicie”** liczy okno startowe pod cel i bilans Δv (rakieta / statek / powrót). Program **„Tylko warp do okna startowego (bez lotu)”** tylko przyspiesza czas do `rdv.windowLeadMin` minut przed oknem i kończy się – potem włączasz właściwy program lotu.
- **Presety** – zapis i wczytanie ustawień wszystkich grup pod nazwą rakiety (silniki i zbiorniki). Gotowe presety z `PluginData/Presets/*.cfg` wczytuje przycisk „Wczytaj presety ponownie” – bez restartu gry.
- **MechJeb** – presety ustawień MechJeba z `PluginData/MechJeb/*.cfg`, wpisywane także w locie.
- **Ustawienia** – wszystkie włączniki w jednym miejscu: ekrany i pulpity w locie (telemetria ze skalą, odliczanie, КУРС, ПУМ, CRT Burana, ПА-3, УС, oś czasu, duży licznik, opisy RU, pulpity po F2) i **„Ułóż okna na ekranie”** (widoczne okna moda w kolumnach od prawej krawędzi, bez nachodzenia), efekty w locie (krzyż Korolewa z siłą, gorące rozdzielenie, odrzut rdzenia), dziennik lotu i narzędzia (sprzątanie statków, pomiar terenu), skala okna F8.

W locie, automatycznie dla rozpoznanego układu Sojuza:

- **Krzyż Korolewa** – odrzucone boczne bloki odchylają się ogonem na zewnątrz i odpadają na boki.
- **Gorące rozdzielenie** – III stopień odpala się chwilę przed wypaleniem rdzenia.
- **Oś czasu lotu** – czasy odrzutu bloków, rdzenia i końca pracy III stopnia w porównaniu z oryginałem.
- **Dziennik lotu (CSV)** – dla każdej rakiety zapisuje co sekundę wszystko, co da się odczytać: pozycję, prędkości, przeciążenie, orbitę, orientację, atmosferę, sterowanie, ciąg, masę, TWR, Δv, zasoby, najgorętsze części oraz osobno dla każdej grupy silników (ciąg, ISP, paliwo, pozostały czas). Zdarzenia: staging, zapłony i zgaśnięcia, odłączenia, zniszczenia, przegrzania, krzyż Korolewa, gorące rozdzielenie. Pliki w `PluginData/Logs/`.
- **Ekran telemetrii w stylu ЦУП** – okno w locie wyglądające jak radziecki pulpit (turkusowa blacha z lakierem młotkowym, bębenkowe liczniki, zielony kineskop, lampki, bursztynowa taśma zdarzeń), opisy RU/PL. Parametry lotu, pozostały czas pracy stopni i wykres trajektorii na żywo (wysokość/zasięg, wysokość, prędkość, ciśnienie dynamiczne, przeciążenie) ze znacznikami stage'ów; porównanie z poprzednim lotem z dziennika. Okno pionowe (kineskop pod lampkami), skalowane uchwytem w prawym dolnym rogu albo suwakiem w F8 → Ustawienia. Po F2 okna moda chowają się razem z interfejsem KSP (telemetria może zostać).
- **Pulpit zbliżenia «КУРС»** – radziecki ekran dokowania (na wzór konsoli Neptun Sojuza i trybu ТОРУ): kineskop z obrazem z kamery portu „Steruj stąd” (pole 60°/20°/6°) i celownikiem peryskopu ВСК, na nim romb tarczy portu celu i krzyż przesunięty o niewspółosiowość. Obraz TV ~25 klatek/s (klucz `tv.fps` w `PluginData/Ustawienia.cfg`). Liczniki Д (odległość), Д' (prędkość zbliżania), przesunięcia i prędkości boczne, kąty φ/ψ/γ, prędkości kątowe ω, wykres fazowy Д–Д' z korytarzem prędkości; lampki ЦЕЛЬ / ПРИЧАЛ / КАСАНИЕ / СЦЕПКА / СКОРОСТЬ. Pokazuje się sam przy celu bliżej niż 20 km.
- **Mapa ЦУП** – mapa trasy lotu jak na ścianie Centrum Kierowania Lotem: lądy z mapy biomów ciała (bez zewnętrznych obrazków), siatka, dzień i noc, trasa celu na 3 okrążenia, wyrzutnia i nasz statek. Na wyrzutni pokazuje okno startowe (licznik Т−, trasa celu w chwili startu, łuk wynoszenia do punktu wstawienia, miejsce celu we wstawieniu z kątem fazy). Na Ziemi radzieckie punkty НИП z zasięgiem widoczności. Przycisk „УСКОР. К ОКНУ” to sam warp do okna, bez programu. Włącznik: F8 → Ustawienia.
- **Pulpit manipulatora (ПУМ)** – sterowanie ramieniem na serwach Breaking Ground: każdy przegub osobno (bęben kąta, zadany kąt, ◄ ■ ► 0, zamek), prędkość napędów, gotowe położenia z etapami, blok chwytaka (uzbrojenie, zwolnienie, luźny/sztywny, lampki) i kamera chwytaka z odległością do obiektu. Ramię opisuje węzeł `RSSB_ARM` w cfg (części, nazwy przegubów, położenia); bez niego pulpit bierze wszystkie serwa obrotowe statku.

Mnożnik paliwa zbiornika pamięta oryginalną pojemność; jest ona sprawdzana z pojemnością części (× skala TweakScale³), więc zmiany skali ani wczytywanie statku jej nie mnożą, a zepsute wartości naprawiają się przy wczytaniu.

Mnożniki są zapisywane per silnik w save i w pliku statku. Prefab części nie jest zmieniany. Zmiana ISP nie zmienia ciągu: przepływ paliwa jest przeliczany. Zmiana ciągu nie zmienia ISP.

## Instalacja

1. Zbuduj projekt (niżej) albo weź gotowy `RSSBalancer.dll`.
2. Skopiuj do `Kerbal Space Program/GameData/RSSBalancer/` pliki:
   - `RSSBalancer.dll`
   - `RSSBalancer.cfg` (patch ModuleManagera, który dodaje moduł do wszystkich silników)
3. Wymaga **ModuleManagera**.

Presety i ustawienia zapisują się w `GameData/RSSBalancer/PluginData/`. Gra musi mieć prawo zapisu w tym folderze.

## Budowanie

Projekt `RSSBalancer.csproj` (.NET Framework 4.7.2) korzysta z bibliotek KSP z `KSP_x64_Data/Managed`. Ścieżkę do gry ustawiasz we właściwości `KSPDir` w pliku `.csproj`. Po zbudowaniu DLL i patch kopiują się same do `GameData/RSSBalancer`.

## Pliki

Kod jest podzielony na foldery według roli; duże klasy są rozbite na pliki `partial` (jedna zakładka / jeden automat na plik).

| Folder | Co zawiera |
|---|---|
| `Core/` | `Paths` (ścieżki GameData/PluginData), `BalancerSettings` (ustawienia), `WindowPrefs` + `WindowLayout` (włącznik, położenie i układanie okien), `Draw` (linie, okręgi, wkręty), `Hud` (F2) |
| `Balancer/` | moduły części `ModuleEngineBalancer` / `ModuleTankBalancer`, grupy silników `EngineGroups`, okno F8 `EngineBalancer` (`EngineBalancer.<Zakładka>Tab.cs`, wspólne „zastosuj wzorzec” w `EngineBalancer.Apply.cs`), presety, odczyt stockowej Δv, kalkulator misji |
| `Templates/` | wzorce rakiet: Sojuz, Energia, Proton, wzorce z plików (`RocketTemplates`) |
| `Program/` | programy lotu: wczytywanie (`FlightPrograms`), automat `FlightProgramRunner` (`.Maneuver`, `.Deorbit`, `.Entry`, `.Hac`, `.Aircraft`, `.AutoOrbit`, `.Rendezvous`, `.Blocks`, `.Conditions`…), `RdvPlanner`, `Tun` (strojenie z `Ustawienia.cfg`), lotniska, profile statków, presety MechJeba |
| `Flight/` | krzyż Korolewa i gorące rozdzielenie, dziennik lotu CSV, dym, sprzątanie statków, pomiar terenu |
| `Windows/` | okna w locie: telemetria ЦУП, odliczanie, КУРС, ПУМ, CRT Burana, ПА-3, УС, kamera TV (`TvFeed`, `TvScreen`) |
| `Skins/` | wygląd: `PanelArt` (grafiki z `PluginData/Panels`), `SovietSkin`, `An28Skin`, `Ap28Skin` (zapasowy wygląd bez grafik) |
| `PluginData/` | cfg: programy, rakiety, profile statków, lotniska, presety, ustawienia, grafiki pulpitów |
| `tools/` | narzędzia offline (Python): `ilcmp.py` – porównanie dwóch DLL metoda po metodzie (IL), `unused.py` – nieużywane metody i pola, `hot.py` – kosztowne wywołania z Update/OnGUI, `panelart/` – wypiekanie grafik pulpitów, symulacje (`rdv_sim.py`, `warp_sim.py`…) |
| `GameData/RSSBalancer/RSSBalancer.cfg` | patch ModuleManagera |

## Wersje bazowe (działające – do porównań i jako kopia zapasowa)

| Gałąź | Wersja | Co na pewno działa |
|---|---|---|
| `baza-buran-1.33` | 1.33 | Buran 1K1: zejście z orbity i automatyczne lądowanie na Jubilejnym |
| `baza-okgli-1.38.1` | 1.38.1 | OK-GLI z Jubilejnego: start z pasa, krąg prostokątny (4 zakręty po 90°), prosta z silnikami, ścieżka 19° i lądowanie; Energia–Buran z prawdziwymi silnikami (RD-170, RD-0120 bez mnożników); planszet ПА-3 |
| `baza-1k1-1.41.3` | 1.41.3 | Pełna misja Energia–Buran 1K1: okno startowe, wynoszenie, ОДУ-1/ОДУ-2 na 251 × 263 km, impuls hamujący i wejście w atmosferę na 2. okrążeniu, podejście przez okrąg HAC (własny projekt, nie jak w oryginale) i lądowanie na pasie 24 Jubilejnego – lot 24.11 23:35: T+3:22:19, na osi, 1690 m za progiem, 449 km/h; profile statków `PluginData/Vehicles` |

Gotowy `RSSBalancer.dll` wersji bazowej leży w `kopie/<wersja>/` – wystarczy skopiować go do `GameData/RSSBalancer/` (przy zamkniętym KSP). Statki do tej wersji: `crafts/` (do `saves/<zapis>/Ships/VAB` albo `SPH`).
