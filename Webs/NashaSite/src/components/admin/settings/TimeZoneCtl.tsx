// The time zone row: a native menu of every zone, labelled with its offset and grouped by region; the stored value stays the IANA id.
import { useEffect, useMemo, useState } from 'react';
import { isEditable, type SettingView } from './model';
import type { CtlProps } from './controls';
import { listTimeZones } from './settings-api';
import { buildZoneGroups, type ZoneGroup } from './time-zones';
import { field, idOf } from './ui';

type Loaded = { state: 'loading' } | { state: 'failed' } | { state: 'ready'; ids: string[] };

// One request per page load; a failure is not remembered, so the next row or reload tries again.
let pending: Promise<Loaded> | null = null;

function loadZoneIds(): Promise<Loaded> {
  pending ??= listTimeZones().then((result): Loaded => {
    if (!result.ok) {
      pending = null;
      return { state: 'failed' };
    }
    return { state: 'ready', ids: result.data.timeZones };
  });
  return pending;
}

export function TimeZoneCtl({ setting, model }: CtlProps) {
  const [loaded, setLoaded] = useState<Loaded>({ state: 'loading' });
  useEffect(() => {
    let live = true;
    void loadZoneIds().then((result) => {
      if (live) {
        setLoaded(result);
      }
    });
    return () => {
      live = false;
    };
  }, []);
  // The offsets are those in force when the menu is built, so a zone in daylight saving shows what its clock reads now.
  const groups = useMemo(
    () => (loaded.state === 'ready' ? buildZoneGroups(loaded.ids, new Date()) : null),
    [loaded],
  );
  return (
    <TimeZoneSelect
      setting={setting}
      groups={groups}
      failed={loaded.state === 'failed'}
      onPick={(id) => {
        model.save(setting, id);
      }}
    />
  );
}

export function TimeZoneSelect(props: {
  setting: SettingView;
  // Null until the list has loaded.
  groups: ZoneGroup[] | null;
  failed: boolean;
  onPick: (id: string) => void;
}) {
  const { setting, groups, failed, onPick } = props;
  const value = typeof setting.value === 'string' ? setting.value : '';
  const listed = groups?.some((group) => group.options.some((option) => option.id === value));
  return (
    <div className="flex w-full flex-col gap-1 sm:w-96">
      <select
        id={idOf(setting.key, 'input')}
        aria-labelledby={idOf(setting.key, 'label')}
        aria-describedby={idOf(setting.key, 'help')}
        aria-busy={groups === null && !failed}
        disabled={!isEditable(setting) || groups === null}
        value={value}
        onChange={(event) => {
          onPick(event.target.value);
        }}
        className={`${field} w-full`}
      >
        {groups === null || listed === false ? <option value={value}>{value}</option> : null}
        {groups?.map((group) => (
          <optgroup key={group.region} label={group.region}>
            {group.options.map((option) => (
              <option key={option.id} value={option.id}>
                {option.label}
              </option>
            ))}
          </optgroup>
        ))}
      </select>
      {failed ? (
        <p className="text-sm font-semibold text-red-800 dark:text-red-300">
          The list of time zones did not load. Reload the page to change this.
        </p>
      ) : null}
    </div>
  );
}
