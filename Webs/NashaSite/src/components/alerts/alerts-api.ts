/*
 * Module Name
 *
 *      alerts-api.ts
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md
 *
 * Abstract
 *
 *      The alarm channel calls, over the generated client. The server checks
 *      the role on every call; nothing here ever holds a Pushover key, the
 *      application token or an unmasked email: the server never sends them.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { api } from '../../api/client';
import type { Schemas } from '../../api/client';
import { settle, type ApiResult } from '../logbook/data/logbook-api';

export type PushoverStatus = Schemas['PushoverStatus'];
export type PushoverRedirect = Schemas['PushoverRedirectResponse'];
export type PushoverReturnRequest = Schemas['PushoverReturnRequest'];
export type PushoverReturnResponse = Schemas['PushoverReturnResponse'];
export type AlertPerson = Schemas['AlertPersonView'];
export type AlertPeople = Schemas['AlertPeopleResponse'];
export type AlertSubscriberRemoved = Schemas['AlertSubscriberRemovedResponse'];
export type SubscriberChecks = Schemas['SubscriberChecksResponse'];
export type PushoverTokenStatus = Schemas['PushoverTokenStatus'];

export type PushoverKind = 'subscribe' | 'unsubscribe';

export function loadPushoverStatus(): Promise<ApiResult<PushoverStatus>> {
  return settle(() => api.GET('/api/alerts/pushover/me'));
}

// The answer holds the address to send the browser to: Pushover's own subscribe
// page.
export function beginPushover(
  kind: PushoverKind,
): Promise<ApiResult<PushoverRedirect>> {
  return settle(() =>
    kind === 'subscribe'
      ? api.POST('/api/alerts/pushover/subscribe')
      : api.POST('/api/alerts/pushover/unsubscribe'),
  );
}

export function returnFromPushover(
  body: PushoverReturnRequest,
): Promise<ApiResult<PushoverReturnResponse>> {
  return settle(() => api.POST('/api/alerts/pushover/return', { body }));
}

export function listAlertPeople(): Promise<ApiResult<AlertPeople>> {
  return settle(() => api.GET('/api/alerts/people'));
}

export function setAlertEmail(
  personId: string,
  email: string,
): Promise<ApiResult<AlertPerson>> {
  return settle(() =>
    api.PUT('/api/alerts/people/{personId}/email', {
      params: { path: { personId } },
      body: { email },
    }),
  );
}

export function clearAlertEmail(
  personId: string,
): Promise<ApiResult<AlertPerson>> {
  return settle(() =>
    api.DELETE('/api/alerts/people/{personId}/email', {
      params: { path: { personId } },
    }),
  );
}

export function removeSubscriber(
  personId: string,
): Promise<ApiResult<AlertSubscriberRemoved>> {
  return settle(() =>
    api.DELETE('/api/alerts/people/{personId}/pushover', {
      params: { path: { personId } },
    }),
  );
}

export function checkSubscribers(): Promise<ApiResult<SubscriberChecks>> {
  return settle(() => api.POST('/api/alerts/check-subscribers'));
}

export function loadPushoverToken(): Promise<ApiResult<PushoverTokenStatus>> {
  return settle(() => api.GET('/api/alerts/pushover-token'));
}

export function savePushoverToken(
  token: string,
): Promise<ApiResult<PushoverTokenStatus>> {
  return settle(() =>
    api.PUT('/api/alerts/pushover-token', { body: { token } }),
  );
}
