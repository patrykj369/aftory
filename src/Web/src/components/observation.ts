// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// How an observation's quality and reasons are shown, shared by the source view and the evidence trail.
import type { EvidenceQuality, Observation } from '../api/sources';

export const qualityClass: Record<EvidenceQuality, string> = {
  verified_observation: 'tag tag--flush tag--verified',
  review_required: 'tag tag--flush tag--review',
  unverified: 'tag tag--flush',
  not_evidence: 'tag tag--flush',
};
/** Reasons that only say "all is well" are not repeated under the tag. */
export const explained = (o: Observation) => (o.recognition?.reasons ?? []).filter((r) => r !== 'all_artifacts_match');
export const flaggedBy = new Set(['disk_changed_since_startup', 'digest_differs_from_release']);
