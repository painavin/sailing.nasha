import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { MORE_PEOPLE, SAMPLE_NOW, SAMPLE_PEOPLE, sampleDetails, sampleSettings } from './fixtures';
import LogbookHome, { ProjectsView, todayLine } from './LogbookHome';
import { summarise, type LogbookApi } from './logbook-api';
import { DEFAULT_LIST_STATE } from './model';
import { NotesLog } from './NotesLog';
import ProjectPage, { ProjectView, cameFromList } from './ProjectPage';
import { BOAT_TIME_ZONE_FALLBACK as TZ } from './time';

type Role = 'owner' | 'crew';

function landing(
  role: Role,
  who: string | null = null,
  people: readonly { key: string; name: string }[] = SAMPLE_PEOPLE,
): string {
  const overview = {
    settings: sampleSettings(role, people),
    projects: sampleDetails(role).map(summarise),
  };
  return renderToStaticMarkup(
    <ProjectsView
      overview={overview}
      state={{ ...DEFAULT_LIST_STATE, who }}
      now={SAMPLE_NOW}
      timeZone={TZ}
      onState={() => undefined}
    />,
  );
}

// `data` is whose answer the API gave: Crew settings over Owner-shaped data checks the page's own guard.
function detail(role: Role, projectId = 'watermaker', data: Role = role): string {
  const settings = sampleSettings(role);
  const found = sampleDetails(data).find((item) => item.project.id === projectId);
  if (found === undefined) {
    throw new Error(`no sample project ${projectId}`);
  }
  const notes = (
    <NotesLog
      api={{} as LogbookApi}
      settings={settings}
      timeZone={TZ}
      now={SAMPLE_NOW}
      projectId={found.project.id}
      projectTitle={found.project.title}
      latestNotes={found.latestNotes}
      notesTotal={Number(found.notesTotal)}
      allNotes={null}
      loadingOlder={false}
      onShowOlder={() => undefined}
      onHideOlder={() => undefined}
      onChanged={() => undefined}
      onReload={() => undefined}
    />
  );
  return renderToStaticMarkup(
    <ProjectView settings={settings} detail={found} timeZone={TZ} now={SAMPLE_NOW} notes={notes} />,
  );
}

const count = (html: string, pattern: RegExp) => html.match(pattern)?.length ?? 0;

describe('landing page', () => {
  it('shows Editor and Owner the money panel, column and sort', () => {
    const html = landing('owner');
    expect(html).toContain('Money · open projects');
    expect(html).toContain('Spent of budget');
    expect(html).toContain('<option value="budget">Budget</option>');
    expect(html).toContain('New project');
  });

  it('gives Crew no money anywhere and no edit controls (decision #36)', () => {
    const html = landing('crew');
    expect(html).not.toContain('data-money');
    expect(html).not.toMatch(/budget|\$\d/i);
    expect(html).not.toContain('New project');
  });

  it('draws the Tasks for switch from the settings’ assignees', () => {
    const html = landing('crew', 'u-81c2');
    expect(html).toContain('<legend>Tasks for</legend>');
    expect(count(html, /name="lb-who"/g)).toBe(3);
    expect(html).toContain('checked="" value="u-81c2"');
    expect(html).toContain('Projects with tasks for <strong>Sam Example</strong>');
    expect(html).toContain('Next task (Sam Example)');
  });

  it('draws the overdue panel as an alert tile', () => {
    expect(landing('crew')).toContain('class="lb-tile lb-alert"');
  });

  it('marks the sorted column for screen readers', () => {
    expect(count(landing('owner'), /aria-sort="ascending"/g)).toBe(1);
  });

  it('shows status as words as well as colour', () => {
    const html = landing('crew');
    expect(html).toContain('lb-st-blocked');
    expect(html).toMatch(/lb-st-blocked"><svg[^>]*>.*?<\/svg>Blocked</);
    expect(html).toContain('<b>Blocked:</b> Waiting for the Lynx Smart BMS');
  });

  it('builds with one h1, a loading message and no logbook data', () => {
    const html = renderToStaticMarkup(<LogbookHome api={{} as LogbookApi} />);
    expect(count(html, /<h1[\s>]/g)).toBe(1);
    expect(html).toContain('Loading the logbook…');
    expect(html).not.toContain('Watermaker');
  });
});

describe('people and dates from the settings', () => {
  it('draws the Tasks for switch for any number of people, wrapping on a phone past three', () => {
    const many = landing('crew', 'u-5be3', [...SAMPLE_PEOPLE, ...MORE_PEOPLE]);
    expect(count(many, /name="lb-who"/g)).toBe(6);
    expect(many).toContain('lb-seg lb-big lb-seg-many');
    expect(many).toContain('checked="" value="u-5be3"');
    expect(many).toContain('Next task (Casey Demo)');
    expect(landing('crew')).not.toContain('lb-seg-many');
  });

  it('writes today’s date in the time zone it is given', () => {
    const lateEvening = new Date('2026-12-09T03:00:00Z');
    expect(todayLine(lateEvening, 'America/New_York')).toBe('Tuesday 8 Dec 2026');
    expect(todayLine(lateEvening, 'Europe/London')).toBe('Wednesday 9 Dec 2026');
  });
});

describe('project page', () => {
  it('drops money for Crew even when the API sends it (decision #36)', () => {
    const html = detail('crew', 'watermaker', 'owner');
    expect(html).not.toContain('data-money');
    expect(html).not.toContain('Receipt');
    expect(html).not.toMatch(/\$\d/);
    expect(html).toContain('Watermaker install guide.pdf');
  });

  it('shows a budget of 0 as $0, not as no budget', () => {
    const overview = {
      settings: sampleSettings('owner'),
      projects: sampleDetails('owner').map(summarise),
    };
    const html = renderToStaticMarkup(
      <ProjectsView
        overview={overview}
        state={{ ...DEFAULT_LIST_STATE, show: 'all' }}
        now={SAMPLE_NOW}
        timeZone={TZ}
        onState={() => undefined}
      />,
    );
    // The rigging inspection has a budget of 1,200 and costs of 0; the solar arch has no money set.
    expect(html).toContain('$0 <span class="lb-muted">of $1,200</span>');
    expect(html).toContain('No budget set');
  });

  it('names an assignee who has left as “Former member”', () => {
    const settings = sampleSettings('crew');
    const found = sampleDetails('crew')[0];
    if (found !== undefined) {
      const gone = {
        ...found,
        tasks: found.tasks.map((task) => ({ ...task, assignedTo: 'u-gone' })),
      };
      const html = renderToStaticMarkup(
        <ProjectView settings={settings} detail={gone} timeZone={TZ} now={SAMPLE_NOW} />,
      );
      expect(html).toContain('Former member');
    }
  });

  it('holds edits while a reload is on its way', () => {
    const settings = sampleSettings('owner');
    const found = sampleDetails('owner')[0];
    if (found !== undefined) {
      const html = renderToStaticMarkup(
        <ProjectView settings={settings} detail={found} timeZone={TZ} now={SAMPLE_NOW} busy />,
      );
      expect(html).toMatch(/<button type="button" class="lb-btn lb-small" disabled="">/);
    }
  });

  it('gives Crew the tasks and notes, but no money and no edit controls', () => {
    const html = detail('crew');
    expect(html).toContain('Tee feed water off the starboard sea chest');
    expect(html).toContain('Feed line run to the sea chest.');
    expect(html).not.toContain('data-money');
    expect(html).not.toContain('Receipt');
    expect(html).not.toMatch(/>\s*(Edit|Delete|Add note|Add task|Edit project)\b/);
  });

  it('gives Editor and Owner money and Edit and Delete on every note (decision #41)', () => {
    const html = detail('owner');
    expect(html).toContain('data-money="true"');
    expect(html).toContain('$6,800');
    expect(html).toContain('Receipt or invoice: Editor and Owner only');
    expect(count(html, /Edit<span class="sr-only"> note from/g)).toBe(5);
    expect(count(html, /Delete<span class="sr-only"> note from/g)).toBe(5);
    expect(html).toContain('Add note');
    expect(html).toContain('Edit project');
    expect(html).toContain('Delete project');
  });

  it('shows the latest notes, newest first, with the rest behind a button', () => {
    const html = detail('crew');
    expect(html).toContain('7 entries, newest first');
    expect(html).toContain('Show 2 older notes');
    expect(html.indexOf('Feed line run')).toBeLessThan(html.indexOf('Membrane housing dry-fitted'));
    expect(html).toContain('aria-label="Note by Alex Sample, 7 Dec 2026, 17:40"');
    expect(html).toContain('Edited 3 Dec 2026, 05:00');
  });

  it('shows the Blocked-because box and the four dates with overdue flags', () => {
    const html = detail('crew', 'lifepo4');
    expect(html).toContain('<b>Blocked because</b> Waiting for the Lynx Smart BMS; ships 15 Dec.');
    for (const label of ['Created', 'Due', 'Started', 'Finished']) {
      expect(html).toContain(`<dt>${label}</dt>`);
    }
    expect(html).toContain('Overdue 3 days');
    expect(html).toContain('Set automatically');
  });

  it('renders attachments: photo thumbnails and PDF chips', () => {
    const html = detail('crew');
    expect(count(html, /class="lb-thumb"/g)).toBe(2);
    expect(html).toContain('Open photo 1 of 2: </span>Starboard sea chest.jpg');
    expect(html).toContain('Watermaker install guide.pdf');
    expect(html).toContain('PDF · 6.8 MB');
  });

  it('builds with one h1 and no project data', () => {
    const html = renderToStaticMarkup(<ProjectPage api={{} as LogbookApi} />);
    expect(count(html, /<h1[\s>]/g)).toBe(1);
    expect(html).toContain('Loading the project…');
  });

  it('goes back through history only when it came from the list', () => {
    const origin = 'https://www.sailingnasha.com';
    expect(cameFromList(`${origin}/logbook/?who=u-3f9a`, origin)).toBe(true);
    expect(cameFromList(`${origin}/logbook`, origin)).toBe(true);
    expect(cameFromList(`${origin}/logbook/project/?id=x`, origin)).toBe(false);
    expect(cameFromList('https://elsewhere.example/logbook/', origin)).toBe(false);
    expect(cameFromList('', origin)).toBe(false);
  });
});
