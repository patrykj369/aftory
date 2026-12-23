# Collector SDK, PHP: wynik przebiegu

Przebieg 2026-12-23 19:23 UTC, Unix, PHP 8.3.6. Oczekiwania zapisane przed przebiegiem: [EXPECTED.md](../../../EXPECTED.md).

Zgodne z oczekiwaniem: 21 z 21.

| Krok | Oczekiwane | Rzeczywiste | Zgodne |
|---|---|---|---|
| 0 manifest lab-php-b101 | identical to fixtures/php/releases | identical | tak |
| 0 manifest lab-php-b102 | identical to fixtures/php/releases | identical | tak |
| 0 manifest lab-php-b103 | identical to fixtures/php/releases | identical | tak |
| 6 policy without the method | quarantined, method_not_in_policy | quarantined, method_not_in_policy | tak |
| 6 warning in the log of PHP-FPM | method_not_in_policy | method_not_in_policy | tak |
| 0 evidence policy | collector-sdk-php-v1 added as a new revision | revision 1 | tak |
| 1 start b102 | verified_observation, lab-php-b102 | verified_observation, lab-php-b102 (all_artifacts_match) | tak |
| 1 node evidence | verified_observation, lab-php-b102 | verified_observation, lab-php-b102 | tak |
| 2 heartbeat of three processes | verified_observation, lab-php-b102 | verified_observation, lab-php-b102 (all_artifacts_match); same processStartedAt: yes, 3 events in 25 s | tak |
| 3 swap without reload | review_required, lab-php-b102 | review_required, lab-php-b102 (all_artifacts_match,disk_changed_since_startup); flagged tree:twig+twig@v3.32.1, app answers: Lab app baseline, Twig 3.32.1 | tak |
| 4 reload on the mixed files | unverified, no release | unverified, no release (no_release_matches); app answers: Lab app baseline, Twig 3.13.0 | tak |
| 5 start b103 (label 2.0.1) | verified_observation, lab-php-b103 | verified_observation, lab-php-b103 (all_artifacts_match) | tak |
| 7 start b102 before the update | verified_observation, lab-php-b102 | verified_observation, lab-php-b102 (all_artifacts_match) | tak |
| 7 update that OPcache sees | verified_observation, lab-php-b103 | verified_observation, lab-php-b103 (all_artifacts_match); app answers: Lab app hotfix, Twig 3.13.0 | tak |
| 8 queue worker before the update | verified_observation, lab-php-b102 | verified_observation, lab-php-b102 (all_artifacts_match) | tak |
| 8 pages after the update | verified_observation, lab-php-b103 | verified_observation, lab-php-b103 (all_artifacts_match) | tak |
| 8 queue worker after the update | review_required, lab-php-b102 | review_required, lab-php-b102 (all_artifacts_match,disk_changed_since_startup); flagged tree:app,tree:twig+twig@v3.32.1 | tak |
| 9 start b102 before the rollback | verified_observation, lab-php-b102 | verified_observation, lab-php-b102 (all_artifacts_match) | tak |
| 9 rollback to b101 | verified_observation, lab-php-b101 | verified_observation, lab-php-b101 (all_artifacts_match) | tak |
| 9 node evidence | verified_observation, lab-php-b101 | verified_observation, lab-php-b101 | tak |
| 10 opt-out | no observation, app answering | 0 observations, app answering: yes | tak |
