# Collector SDK, C++: wynik przebiegu

Przebieg 2026-12-23 20:12 UTC, Unix, ldd (Ubuntu GLIBC 2.39-0ubuntu8.12) 2.39. Oczekiwania zapisane przed przebiegiem: [EXPECTED.md](../../../EXPECTED.md).

Zgodne z oczekiwaniem: 20 z 20.

| Krok | Oczekiwane | Rzeczywiste | Zgodne |
|---|---|---|---|
| 0 manifest lab-native-b101 | identical to fixtures/native/releases | identical | tak |
| 0 manifest lab-native-b102 | identical to fixtures/native/releases | identical | tak |
| 0 manifest lab-native-b103 | identical to fixtures/native/releases | identical | tak |
| 0 manifest lab-native-b104 | identical to fixtures/native/releases | identical | tak |
| 6 policy without the method | quarantined, method_not_in_policy | quarantined, method_not_in_policy | tak |
| 6 warning in the application's log | method_not_in_policy | method_not_in_policy | tak |
| 0 evidence policy | collector-sdk-native-v1 added as a new revision | revision 1 | tak |
| 1 start b102 | verified_observation, lab-native-b102 | verified_observation, lab-native-b102 (all_artifacts_match) | tak |
| 1 node evidence | verified_observation, lab-native-b102 | verified_observation, lab-native-b102 | tak |
| 2 heartbeat of three workers | verified_observation, lab-native-b102 | verified_observation, lab-native-b102 (all_artifacts_match); same processStartedAt: yes, 3 events in 25 s | tak |
| 3 swap without restart | review_required, lab-native-b102 | review_required, lab-native-b102 (all_artifacts_match,disk_changed_since_startup); flagged liblz4.so.1, app answers: Lab app 2.0.1 baseline, lz4 1.10.0 | tak |
| 4 restart on the mixed files | unverified, no release | unverified, no release (no_release_matches); app answers: Lab app 2.0.1 baseline, lz4 1.9.3 | tak |
| 5 start b103 (label 2.0.1) | verified_observation, lab-native-b103 | verified_observation, lab-native-b103 (all_artifacts_match) | tak |
| 7 start b102 before the reload | verified_observation, lab-native-b102 | verified_observation, lab-native-b102 (all_artifacts_match) | tak |
| 7 new workers with the libraries of b103 | verified_observation, lab-native-b103 | verified_observation, lab-native-b103 (all_artifacts_match); app answers: Lab app 2.0.1 hotfix, lz4 1.9.3 | tak |
| 8 start b102 before the rollback | verified_observation, lab-native-b102 | verified_observation, lab-native-b102 (all_artifacts_match) | tak |
| 8 rollback to b101 | verified_observation, lab-native-b101 | verified_observation, lab-native-b101 (all_artifacts_match) | tak |
| 8 node evidence | verified_observation, lab-native-b101 | verified_observation, lab-native-b101 | tak |
| 9 static linking | verified_observation, lab-native-b104 | verified_observation, lab-native-b104 (all_artifacts_match); artifacts: shopd | tak |
| 10 opt-out | no observation, app answering | 0 observations, app answering: yes | tak |
