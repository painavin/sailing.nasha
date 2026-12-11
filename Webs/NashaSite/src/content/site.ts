// The public pages' words and photos, kept in one file so they can be edited without touching the layout.
// Anything marked PLACEHOLDER is a stand-in for Navin to rewrite.
import type { ImageMetadata } from 'astro';
import nashaAtAnchor from '../assets/photos/nasha-at-anchor.jpg';
import irishPhoto from '../assets/photos/irish.jpg';
import navinShannonPhoto from '../assets/photos/navin-shannon.jpg';
import saoirsePhoto from '../assets/photos/saoirse.jpg';
import sunsetFromBow from '../assets/photos/sunset-from-bow.jpg';

export interface Photo {
  src: ImageMetadata;
  // Q13: every photo has a description.
  alt: string;
  caption?: string;
}

export interface CrewMember {
  name: string;
  role: string;
  bio: string;
  pronunciation?: string;
}

export interface Category {
  title: string;
  summary: string;
}

export interface SocialLink {
  name: 'Facebook' | 'Instagram' | 'YouTube';
  // Leave undefined until the account exists; the footer then shows "Coming soon".
  url?: string;
}

export const site = {
  name: 'SV Nasha',
  longName: 'Sailing Vessel Nasha',
  boat: 'Lagoon 42',
  year: 2020,
  hailingPort: 'Seattle, WA',
  // S2: a broad region only, never a place.
  cruisingRegion: 'Florida',
  description:
    'SV Nasha is a 2020 Lagoon 42 sailing catamaran. Hailing port Seattle, WA; cruising Florida.',
} as const;

export const heroPhoto: Photo = {
  src: sunsetFromBow,
  alt: 'Sunset over open water, seen from the bow of a catamaran, with a sail on the left.',
  // A newline in a caption is rendered as <br /> by Hero.
  caption: 'Sunset from the starboard\nbow of Nasha crossing the Caribbean', // PLACEHOLDER caption
};

export const humans = {
  photo: {
    src: navinShannonPhoto,
    alt: 'Navin and Shannon smiling in a selfie by the water at sunset.',
  } satisfies Photo,
  members: [
    {
      name: 'Navin',
      role: 'Crew',
      // PLACEHOLDER bio: Navin to write.
      bio: 'The “Na” in Nasha. A longer hello from Navin is on its way.',
    },
    {
      name: 'Shannon',
      role: 'Crew',
      // PLACEHOLDER bio: Navin and Shannon to write.
      bio: 'The “Sha” in Nasha. A longer hello from Shannon is on its way.',
    },
  ] satisfies CrewMember[],
};

export const cats: (CrewMember & { photo: Photo })[] = [
  {
    name: 'Irish',
    role: 'Ship’s cat',
    // PLACEHOLDER bio: Navin to write.
    bio: 'Our black cat, and she knows every warm spot on board.',
    photo: {
      src: irishPhoto,
      alt: 'Irish, a black cat, stretched out on her back under a cream blanket.',
    },
  },
  {
    name: 'Saoirse',
    role: 'Ship’s cat',
    pronunciation: 'SEER-sha',
    // PLACEHOLDER bio: Navin to write. The meaning of the name is confirmed.
    bio: 'Our medium-haired tabby. Her name is Irish for “freedom”.',
    photo: {
      src: saoirsePhoto,
      alt: 'Saoirse, a medium-haired brown tabby cat with green eyes, curled up on a plaid blanket.',
    },
  },
];

export const aboutPhoto: Photo = {
  src: nashaAtAnchor,
  alt: 'Nasha, a white Lagoon 42 catamaran, at anchor on calm blue water with a wooded shoreline behind her.',
  caption: 'Nasha at anchor', // PLACEHOLDER caption
};

// PLACEHOLDER categories: Navin to confirm. They become links when the journal arrives (Phase 2).
export const categories: Category[] = [
  { title: 'Passages', summary: 'Where we sailed, and how it went.' },
  { title: 'Life aboard', summary: 'Everyday life on board.' },
  { title: 'Boat projects', summary: 'Fixes, upgrades and lessons learned.' },
  { title: 'Ship’s cats', summary: 'Irish and Saoirse, at sea.' },
];

export const socialLinks: SocialLink[] = [
  { name: 'Facebook' },
  { name: 'Instagram' },
  { name: 'YouTube' },
];

export interface Spec {
  name: string;
  value: string;
}

// PLACEHOLDER specs (F6), shown with "Sample data": length, beam and draft are the Lagoon 42's usual
// published figures, written from memory and not checked. Navin to confirm all of them.
export const boatSpecs: Spec[] = [
  { name: 'Length overall', value: '12.8 m (42 ft)' },
  { name: 'Beam', value: '7.7 m (25 ft)' },
  { name: 'Draft', value: '1.25 m (4 ft 1 in)' },
  { name: 'Mast clearance', value: 'To be measured' },
  { name: 'Displacement', value: 'Sample: 12.5 t' },
  { name: 'Sail area', value: 'Sample: main 60 m², genoa 39 m²' },
  { name: 'Engines', value: 'Sample: 2 × 57 hp diesel' },
  { name: 'Tanks', value: 'Sample: fuel 2 × 300 L, water 300 L' },
];

// PLACEHOLDER equipment (F6): names and makes only, never serials, costs or where it is aboard.
// Built from the equipment register (F4) once the logbook has one.
export const equipment: Spec[] = [
  { name: 'Monitoring', value: 'Victron Cerbo GX' },
  { name: 'Navigation', value: 'Sample make and model' },
  { name: 'Watermaker', value: 'Sample make and model' },
];

// S1 general plans, shown with "Sample data". PLACEHOLDER: never a place, a date or a route (S2, S3).
export const generalPlans = 'Sample: heading south as the weather allows.';
