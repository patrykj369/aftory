# Collector SDK dla JVM: wynik przebiegu (PSCP-089)

Przebieg 2026-12-15 17:37 UTC, Unix, openjdk version "21.0.13.1" 2026-11-17. Oczekiwania zapisane przed przebiegiem: [EXPECTED.md](../../../EXPECTED.md).

Zgodne z oczekiwaniem: 12 z 12.

| Krok | Oczekiwane | Rzeczywiste | Zgodne |
|---|---|---|---|
| 0 manifest lab-java-b101 | identical to fixtures/java/releases | identical | tak |
| 0 manifest lab-java-b102 | identical to fixtures/java/releases | identical | tak |
| 0 manifest lab-java-b103 | identical to fixtures/java/releases | identical | tak |
| 6 policy without the method | quarantined, method_not_in_policy | quarantined, method_not_in_policy | tak |
| 0 evidence policy | collector-sdk-jvm-v1 added as a new revision | revision 1 | tak |
| 1 start b102 | verified_observation, lab-java-b102 | verified_observation, lab-java-b102 (all_artifacts_match); commons-text loaded: false | tak |
| 1 node evidence | verified_observation, lab-java-b102 | verified_observation, lab-java-b102 | tak |
| 2 heartbeat | verified_observation, lab-java-b102 | verified_observation, lab-java-b102 (all_artifacts_match); same processStartedAt: yes, commons-text loaded: yes | tak |
| 3 swap without restart | review_required, lab-java-b102 | review_required, lab-java-b102 (all_artifacts_match,disk_changed_since_startup); flagged commons-text-1.10.0.jar, app answering: yes | tak |
| 4 restart on the mixed files | unverified, no release | unverified, no release (no_release_matches) | tak |
| 5 start b103 (label 2.0.1) | verified_observation, lab-java-b103 | verified_observation, lab-java-b103 (all_artifacts_match) | tak |
| 7 opt-out | no observation, app answering | 0 observations, app answering: yes | tak |
