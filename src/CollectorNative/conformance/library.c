/* SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 */
int conformance_ready(void);
#ifdef ANOTHER
int conformance_ready(void) { return 2; }
#else
int conformance_ready(void) { return 1; }
#endif
