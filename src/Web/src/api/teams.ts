// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Teams, who is on call and who stands in (PSCP-146, docs/101). The server works out the turns.
import { api } from './client';

export interface Person {
  id: string;
  name: string | null;
}

export interface Shift {
  person: Person;
  from: string;
  /** Null: until somebody changes it. */
  to: string | null;
  substitute: boolean;
}

export interface Team {
  id: string;
  name: string;
  description: string | null;
  lead: Person | null;
  members: Person[];
  products: { id: string; name: string }[];
  /** The members who take turns, in order. */
  rotation: string[];
  shiftDays: number;
  rotationStart: string;
  handoverTime: string;
  timeZone: string;
  /** Who is on call now and next, the current one first. */
  shifts: Shift[];
  substitutes: { id: string; person: Person; from: string; to: string }[];
  openAlerts: number;
  unacknowledged: number;
  revision: number;
  updatedAt: string;
}

export interface TeamList {
  items: Team[];
  productsWithoutTeam: { id: string; name: string }[];
  maxTeams: number;
}

export interface TeamInput {
  name: string;
  description: string;
  leadId: string | null;
  memberIds: string[];
  productIds: string[];
  rotation: string[];
  shiftDays: number;
  rotationStart: string;
  handoverTime: string;
  timeZone: string;
  revision?: number;
}

const at = (id: string) => `/teams/${encodeURIComponent(id)}`;

export const listTeams = (tenantId: string, signal?: AbortSignal) => api<TeamList>('/teams', { tenantId, signal });

export const saveTeam = (tenantId: string, id: string | null, input: TeamInput) =>
  api<Team>(id ? at(id) : '/teams', { method: id ? 'PUT' : 'POST', tenantId, body: input });

export const removeTeam = (tenantId: string, id: string) => api<undefined>(at(id), { method: 'DELETE', tenantId });

export const addSubstitute = (tenantId: string, id: string, input: { userId: string; from: string; to: string }) =>
  api<Team>(`${at(id)}/substitutes`, { method: 'POST', tenantId, body: input });

export const removeSubstitute = (tenantId: string, id: string, substituteId: string) =>
  api<undefined>(`${at(id)}/substitutes/${encodeURIComponent(substituteId)}`, { method: 'DELETE', tenantId });
