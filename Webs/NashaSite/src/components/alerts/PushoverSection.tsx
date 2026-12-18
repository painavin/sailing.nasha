/*
 * Module Name
 *
 *      PushoverSection.tsx
 *
 * Abstract
 *
 *      The Pushover alarms section of the account page: only for Crew, Lookout,
 *      Editor and Owner (anyone else sees nothing at all).
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useEffect, useState } from 'react';
import { api } from '../../api/client';
import { settle } from '../logbook/data/logbook-api';
import { canSubscribe } from './alerts-model';
import { PushoverControls } from './PushoverControls';

export default function PushoverSection() {
  const [allowed, setAllowed] = useState(false);

  useEffect(() => {
    let alive = true;
    void settle(() => api.GET('/api/me')).then((me) => {
      if (alive && me.ok && me.data.signedIn) {
        setAllowed(canSubscribe(me.data.roles));
      }
    });
    return () => {
      alive = false;
    };
  }, []);

  if (!allowed) {
    return null;
  }
  return (
    <section
      aria-labelledby="pushover-heading"
      className="mt-8 border-t border-line pt-6"
    >
      <h2 id="pushover-heading" className="font-display text-xl font-semibold">
        Pushover alarms
      </h2>
      <div className="mt-3">
        <PushoverControls idPrefix="account-pushover" />
      </div>
    </section>
  );
}
