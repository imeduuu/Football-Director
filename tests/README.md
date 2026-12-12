# Cobertura de pruebas por etapa GDD

Esta matriz enlaza las etapas E01–E08 del GDD v1.4 con las suites actuales. Las pruebas omitidas conservan la etapa que debe activarlas en `PendingInvariantsTests.cs`.

| Etapa | Cobertura automatizada | Pendiente para cerrar la etapa |
|---|---|---|
| E01 · Núcleo determinista | `Pcg32Tests`, `DetMathTests`, `SeedDeriverTests`, `RandomDistributionsTests`, `StableSortTests`, `SimulationFormulasTests`, `CoreGoldenTests`, `ImplementedInvariantsTests` | Ejecutar la matriz CI completa en Ubuntu, Windows y macOS; validar hashes golden en esas plataformas. |
| E02 · Dominio y datos | `OvrCalculatorTests`, `RoleProfilesTests`, `FormationCatalogTests`, `InvariantCheckerTests`, `ParamsConfigTests`, `SmokeTests` | Mantener alineada la semántica de familiaridad del OVR con cualquier aclaración futura del GDD. |
| E03 · Mundo inicial | `AttributeGeneratorTests`, `NameGeneratorTests`, `SquadGeneratorTests`, `WorldGeneratorTests`, `WorldGoldenTests` | Completar generación y validar bandas poblacionales de jugadores/regens a escala de mundo. |
| E04 · Competiciones | La estructura de fixtures se verifica en `tests/schema/test_schema_v1.py`; la jornada procesa fixtures mixtos y clasificación en el motor de cierre | Completar calendario de liga/copa completo y activar los invariantes de copa pendientes. |
| E05 · Motor de partidos | `MatchdaySimulatorTests`, `MatchdayProcessorTests` y `SimulationFormulasTests` cubren motor, equivalencia full/headless, reproducibilidad y registros medidos | Mantener cobertura de calibración estadística masiva y ampliar los invariantes omitidos al alcanzar balance cerrado. |
| E06 · Gestión Slice | Cobertura de dominio mediante `InvariantCheckerTests`, `SimulationFormulasTests` y persistencia de FIT/MOR en `SqliteMatchdayStoreTests` | Añadir suites de gestión para plantillas, alineaciones, finanzas y mercado cuando esos sistemas sean implementados. |
| E07 · Calibración QA | Propiedades locales en `SimulationFormulasTests`; configuración validada en `ParamsConfigTests` | Ejecutar simulaciones estadísticas grandes con semillas registradas y cerrar bandas de aceptación del GDD. |
| E08 · Persistencia | `SqliteSaveDatabaseTests` cubre migraciones desde las versiones 1–6, integridad, preservación y versión futura; `SqliteWorldStoreTests` cubre el guardado y la carga del mundo generado (ida y vuelta con el hash golden de 10 y 20 clubes, FIT/MOR iniciales, atomicidad y rechazo de datos incompletos); `SqliteMatchdayStoreTests` cubre transacción, reintento, concurrencia y rollback | Mantener la matriz verde y añadir escenarios de migración nuevos para cada versión estructural publicada. |

Las etapas E01 y E02 aparecen cerradas en el plan del GDD, pero el estado de una etapa se confirma con sus criterios de aceptación completos y CI verde, no solo por la existencia de estas suites.
