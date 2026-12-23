# Collector SDK, Python: wynik przebiegu

Przebieg 2026-12-23 14:53 UTC, Unix, Python 3.13.18. Oczekiwania zapisane przed przebiegiem: [EXPECTED.md](../../../EXPECTED.md).

Zgodne z oczekiwaniem: 16 z 16.

| Krok | Oczekiwane | Rzeczywiste | Zgodne |
|---|---|---|---|
| 0 manifest lab-python-b101 | identical to fixtures/python/releases | identical | tak |
| 0 manifest lab-python-b102 | identical to fixtures/python/releases | identical | tak |
| 0 manifest lab-python-b103 | identical to fixtures/python/releases | identical | tak |
| 6 policy without the method | quarantined, method_not_in_policy | quarantined, method_not_in_policy | tak |
| 6 warning in the application's log | method_not_in_policy | method_not_in_policy | tak |
| 0 evidence policy | collector-sdk-python-v1 added as a new revision | revision 1 | tak |
| 1 start b102 | verified_observation, lab-python-b102 | verified_observation, lab-python-b102 (all_artifacts_match) | tak |
| 1 node evidence | verified_observation, lab-python-b102 | verified_observation, lab-python-b102 | tak |
| 2 heartbeat of three workers | verified_observation, lab-python-b102 | verified_observation, lab-python-b102 (all_artifacts_match); same processStartedAt: yes, 3 events in 25 s | tak |
| 3 swap without restart | review_required, lab-python-b102 | review_required, lab-python-b102 (all_artifacts_match,disk_changed_since_startup); flagged tree:jinja2@3.1.6, app answers: lab-python-app baseline, Jinja2 3.1.6 | tak |
| 4 restart on the mixed files | unverified, no release | unverified, no release (no_release_matches); app answers: lab-python-app baseline, Jinja2 3.1.5 | tak |
| 5 start b103 (label 2.0.1) | verified_observation, lab-python-b103 | verified_observation, lab-python-b103 (all_artifacts_match) | tak |
| 7 start b102 before the reload | verified_observation, lab-python-b102 | verified_observation, lab-python-b102 (all_artifacts_match) | tak |
| 7 reload with the files of b103 | verified_observation, lab-python-b103 | verified_observation, lab-python-b103 (all_artifacts_match); app answers: lab-python-app hotfix, Jinja2 3.1.5 | tak |
| 8 bytecode of another version | unverified, no release | unverified, no release (no_release_matches); app answers: lab-python-app baseline, Jinja2 3.1.5 | tak |
| 9 opt-out | no observation, app answering | 0 observations, app answering: yes | tak |
