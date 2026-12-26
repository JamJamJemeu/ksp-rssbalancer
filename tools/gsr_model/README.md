# Model rozpędzania GSR 4 (Spiral 50-50) – sprawdzenie programu „pattern = release” offline

- `model.py` – ciąg AL-51F z krzywych części (velCurve × atmCurve × 171,6 kN × 4; zgodny z dziennikiem 26.12 03:46 co do kN),
  krzywe nośne/oporowe SpiralGSR.
- `atm.csv` – gęstość i prędkość dźwięku z wysokością (z dzienników GSR 3 i GSR 4, RSS).
- `sim.py` – masa punktowa: opór D/q(M) i siła nośna dopasowane do lotu 03:46, prawo sterowania jak w
  `FlightProgramRunner.ReleaseClimb` (zadane q z Macha, wysokość z gęstości, łagodne zmiany prędkości pionowej,
  automat prędkości do 1,15 × q), MechJeb jako opóźnienie toru 2 s.

`python3 sim.py` – wynik 26.12: Mach 6 na 27,9 km po ~590 s (opór ×1,4 / ciąg ×0,85: do 810 s), q najwyżej ~46 kPa, 1,2 g.
Ogranicznik prędkości: `tools/limit_test/run.sh <dziennik.csv>`.
