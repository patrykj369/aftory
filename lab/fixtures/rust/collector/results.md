# Collector SDK, Rust: wynik przebiegu

Przebieg 2026-12-23 20:20 UTC, Unix, rustc 1.97.0 (2d8144b78 2026-07-07). Oczekiwania zapisane przed przebiegiem: [EXPECTED.md](../../../EXPECTED.md).

Zgodne z oczekiwaniem: 16 z 16.

| Krok | Oczekiwane | Rzeczywiste | Zgodne |
|---|---|---|---|
| 0 manifest lab-rust-b101 | identical to fixtures/rust/releases | identical | tak |
| 0 manifest lab-rust-b102 | identical to fixtures/rust/releases | identical | tak |
| 0 manifest lab-rust-b103 | identical to fixtures/rust/releases | identical | tak |
| 6 policy without the method | quarantined, method_not_in_policy | quarantined, method_not_in_policy | tak |
| 6 warning in the application's log | method_not_in_policy | method_not_in_policy | tak |
| 0 evidence policy | collector-sdk-native-v1 added as a new revision | revision 1 | tak |
| 1 start b102 | verified_observation, lab-rust-b102 | verified_observation, lab-rust-b102 (all_artifacts_match); artifacts: shopd | tak |
| 1 node evidence | verified_observation, lab-rust-b102 | verified_observation, lab-rust-b102 | tak |
| 2 heartbeat | verified_observation, lab-rust-b102 | verified_observation, lab-rust-b102 (all_artifacts_match); same processStartedAt: yes | tak |
| 3 swap without restart | review_required, lab-rust-b102 | review_required, lab-rust-b102 (all_artifacts_match,disk_changed_since_startup); flagged shopd, app answers: Lab app 2.0.1 baseline, library 1.5.5 | tak |
| 4 restart, b103 (label 2.0.1) | verified_observation, lab-rust-b103 | verified_observation, lab-rust-b103 (all_artifacts_match); app answers: Lab app 2.0.1 hotfix, library 1.5.4 | tak |
| 5 replaced before the first look | review_required, lab-rust-b102 | review_required, lab-rust-b102 (all_artifacts_match,disk_changed_since_startup); flagged shopd | tak |
| 7 start b102 before the rollback | verified_observation, lab-rust-b102 | verified_observation, lab-rust-b102 (all_artifacts_match) | tak |
| 7 rollback to b101 | verified_observation, lab-rust-b101 | verified_observation, lab-rust-b101 (all_artifacts_match) | tak |
| 7 node evidence | verified_observation, lab-rust-b101 | verified_observation, lab-rust-b101 | tak |
| 8 opt-out | no observation, app answering | 0 observations, app answering: yes | tak |
