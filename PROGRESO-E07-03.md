# Progreso E07-03 — Auditoría sección 19 del motor V10_11

Estado al 2026-12-03. Ejecución interrumpida a petición del usuario (apagado del PC):
no se lanzan más lotes. Config y código **no** se tocaron durante las ejecuciones.

- Motor: `V10_11` (por defecto en `tools/BT.Balance`).
- `config/params.json` SHA-256: `1258184b74e4f555b32dbab5b7d430cc2cf68c73384d0258a280466d36079e73`
  (coincide con la columna `configSha256` de cada `matches.csv`).
- 100.000 partidos por ejecución. Solo se conserva `matches.csv` (~41 MB); `events.csv`,
  `player-ratings.csv` y `simulation.json` (~7 GB) se borran tras cada ejecución.
- Datos en `out/e07-03/` (ignorado por git). Lista completa de ejecuciones: `out/e07-03/runs.txt`;
  pendientes: `out/e07-03/pending.txt`.

## Ejecuciones terminadas

| Escenario | Semilla | Hash config | CSV | Tamaño (bytes) | `matches.csv` SHA-256 |
|---|---|---|---|---:|---|
| home-identical-d1 | 2026120301 | `1258184b…9e73` | `out/e07-03/home-identical-d1-2026120301/matches.csv` | 41328293 | `35d460d72c34797fc57cd4951e18b45451bb5d50e1da7787148381a7e78f69c1` |
| home-identical-d1 | 2026120302 | `1258184b…9e73` | `out/e07-03/home-identical-d1-2026120302/matches.csv` | 41327851 | `1fb7d1bfa907993f758bbc754a75f216dcd749b1e5f9eef22803713478eca230` |
| home-identical-d2 | 2026120303 | `1258184b…9e73` | `out/e07-03/home-identical-d2-2026120303/matches.csv` | 41325084 | `af86916ec1cedcb2ffaeef2cc34c657c9303037dbaf7821c8562f90ef75010ef` |
| home-identical-d2 | 2026120304 | `1258184b…9e73` | `out/e07-03/home-identical-d2-2026120304/matches.csv` | 41324856 | `0ae6718fa8da3220a5a9da09ec720d9794c6017f1d502b5e52a2e8181b3d2692` |
<!-- LOTE2 -->

Todas con 100.000 filas, `exit=0` y log `PASS: exported 100000 matches` (`out/e07-03/<run>.log`).

## Ejecuciones pendientes (18)

| Escenario | Semillas |
|---|---|
| neutral-identical-d1 | 2026120305, 2026120306 |
| neutral-identical-d2 | 2026120307, 2026120308 |
| plus10-d1-neutral | 2026120309, 2026120310 |
| plus10-d2-neutral | 2026120311, 2026120312 |
| plus19-d1-neutral | 2026120313, 2026120314 |
| plus19-d2-neutral | 2026120315, 2026120316 |
| plus20-d1-neutral | 2026120317, 2026120318 |
| plus20-d2-neutral | 2026120319, 2026120320 |
| `artifacts/balance-audit-2026-11-30/home-attacking-tactics-d1.json` (tratamiento táctico) | 2026120321, 2026120322 |

## Comando para lanzar solo las pendientes

Desde Git Bash, en la raíz del proyecto (4 en paralelo, ~10,5 min por lote de 4, ~50 min en total;
~30 GB libres de disco mientras corren):

```bash
cd /c/quepaaa/movil
dotnet build tools/BT.Balance/BT.Balance.csproj
xargs -P 4 -L 1 bash -c 'n=$(basename "$0" .json)-$1; dotnet run --no-build --project tools/BT.Balance/BT.Balance.csproj -- simulate --scenario "$0" --matches 100000 --seed "$1" --output out/e07-03/$n > out/e07-03/$n.log 2>&1; echo exit=$? >> out/e07-03/$n.log; rm -f out/e07-03/$n/events.csv out/e07-03/$n/player-ratings.csv out/e07-03/$n/simulation.json' < out/e07-03/pending.txt
grep -H exit out/e07-03/*.log
```

Comprobar antes que `sha256sum config/params.json` sigue dando `1258184b…9e73`; si cambió, las
ejecuciones nuevas no son comparables con las ya hechas.

## Paso siguiente: análisis e informe PASS/FAIL

1. Analizar con `tools/balance-check/balance_check.py` (bandas en `tools/balance-check/bands.json`;
   Wilson para proporciones, normal para goles/partido, delta para gol/xG y efecto táctico; FAIL solo
   si las dos ejecuciones quedan fuera de banda):

   ```bash
   O=out/e07-03
   python -I tools/balance-check/balance_check.py --profile home --baseline $O/home-identical-d1-2026120301 $O/home-identical-d1-2026120302 --treatment $O/home-attacking-tactics-d1-2026120321 $O/home-attacking-tactics-d1-2026120322
   python -I tools/balance-check/balance_check.py --profile home       --baseline $O/home-identical-d2-2026120303 $O/home-identical-d2-2026120304
   python -I tools/balance-check/balance_check.py --profile neutral    --baseline $O/neutral-identical-d1-2026120305 $O/neutral-identical-d1-2026120306
   python -I tools/balance-check/balance_check.py --profile neutral    --baseline $O/neutral-identical-d2-2026120307 $O/neutral-identical-d2-2026120308
   python -I tools/balance-check/balance_check.py --profile ovr10      --baseline $O/plus10-d1-neutral-2026120309 $O/plus10-d1-neutral-2026120310
   python -I tools/balance-check/balance_check.py --profile ovr10      --baseline $O/plus10-d2-neutral-2026120311 $O/plus10-d2-neutral-2026120312
   python -I tools/balance-check/balance_check.py --profile ovr-report --baseline $O/plus19-d1-neutral-2026120313 $O/plus19-d1-neutral-2026120314
   python -I tools/balance-check/balance_check.py --profile ovr-report --baseline $O/plus19-d2-neutral-2026120315 $O/plus19-d2-neutral-2026120316
   python -I tools/balance-check/balance_check.py --profile ovr20      --baseline $O/plus20-d1-neutral-2026120317 $O/plus20-d1-neutral-2026120318
   python -I tools/balance-check/balance_check.py --profile ovr20      --baseline $O/plus20-d2-neutral-2026120319 $O/plus20-d2-neutral-2026120320
   ```

2. Redactar `artifacts/balance-audit-2026-12-03/report.md` (V10_11 frente a V10_10 del 2026-11-30):
   goles/partido, 1X2, gol/xG, marcadores, empates y efecto táctico con IC; bandas de la sección 19;
   veredicto PASS/FAIL global (gate E07), con semillas, hashes y comandos de reproducción.
