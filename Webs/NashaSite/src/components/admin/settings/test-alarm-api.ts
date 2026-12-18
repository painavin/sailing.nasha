/*
 * Module Name
 *
 *      test-alarm-api.ts
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md
 *
 * Abstract
 *
 *      The Test alarm row's two calls, over the generated client. Owner only on
 *      the server.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { api } from '../../../api/client';
import type { Schemas } from '../../../api/client';
import { settle } from '../../logbook/data/logbook-api';
import type { ApiResult } from '../../logbook/data/logbook-api';

export type TestAlarmResponse = Schemas['TestAlarmResponse'];
export type TestAlarmView = Schemas['TestAlarmView'];
export type TestAlarmPersonView = Schemas['TestAlarmPersonView'];

export function loadTestAlarm(): Promise<ApiResult<TestAlarmResponse>> {
  return settle(() => api.GET('/api/alerts/test'));
}

// Confirmed here, and again on the server: the body says the Owner has seen the
// question.
export function sendTestAlarm(): Promise<ApiResult<TestAlarmResponse>> {
  return settle(() =>
    api.POST('/api/alerts/test', { body: { confirm: true } }),
  );
}
