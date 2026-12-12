import { usePublicSite } from '../../lib/public-site/use-public-site';

// S1: the general plans text from the public site values; plain text only, never HTML or links.
// Until an answer is known the block holds its space, so the card does not jump when the text arrives.
export default function GeneralPlans() {
  const { known, values } = usePublicSite();
  if (!known) {
    return <div className="mt-5 min-h-[4lh] border-t border-transparent pt-4" aria-hidden="true" />;
  }
  if (values.generalPlans === '') {
    return null;
  }
  return (
    <div className="mt-5 border-t border-line pt-4">
      <p className="eyebrow text-ink-muted">General plans</p>
      <p className="mt-1.5 whitespace-pre-line" data-testid="general-plans">
        {values.generalPlans}
      </p>
    </div>
  );
}
