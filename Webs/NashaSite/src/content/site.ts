/*
 * Module Name
 *
 *      site.ts
 *
 * Reference
 *
 *      docs/architecture/site/accessibility-and-performance.md section 1
 *      docs/architecture/site/site-design.md section 7.4
 *
 * Abstract
 *
 *      The public pages' words and photos, kept in one file so they can be edited without touching the layout.
 *      Anything marked PLACEHOLDER is a stand-in for Navin to rewrite.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { ImageMetadata } from 'astro';
import nashaAtAnchor from '../assets/photos/nasha-at-anchor.jpg';
import irishPhoto from '../assets/photos/irish.png';
import navinShannonPhoto from '../assets/photos/navin-shannon.jpg';
import saoirsePhoto from '../assets/photos/saoirse.png';
import sunsetFromBow from '../assets/photos/sunset-from-bow.jpg';

export interface Photo {
  src: ImageMetadata;
  // Every photo has a description.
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
  description:
    'A 2020 Lagoon 42 catamaran, crewed by Navin, Shannon and two ship’s cats. Her hailing port is Seattle.',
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
    bio: 'Our medium-haired tabby. Her name is Gaeilge for “freedom”.',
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

// Real specs, imperial first with metric in brackets.
export const boatSpecs: Spec[] = [
  { name: 'Length overall', value: '42 ft (12.8 m)' },
  { name: 'Beam', value: '25 ft 3 in (7.7 m)' },
  { name: 'Draft', value: '4 ft 1 in (1.25 m)' },
  { name: 'Mast clearance', value: '67 ft 7 in (20.6 m)' },
  { name: 'Displacement', value: '26,700 lb (12.1 t)' },
  { name: 'Sail area', value: 'Main 592 ft² (55 m²), self-tacking jib 377 ft² (35 m²), gennaker' },
  { name: 'Engines', value: '2 × Yanmar 57 hp (4JH57), SD60 saildrives' },
  { name: 'Fresh water tank', value: '79 US gal (300 L)' },
  { name: 'Fuel capacity', value: '2 × 75 US gal tanks (2 × 284 L)' },
  { name: 'Cabins', value: "3 (owner's version)" },
  { name: 'Design', value: 'VPLP, interiors by Nauta Design' },
];

// PLACEHOLDER equipment: names and makes only, never serials, costs or where it is aboard.
// Built from the equipment register (docs/features.md#equipment-register) once the logbook has one.
export const equipment: Spec[] = [
  { name: 'Monitoring', value: 'Victron Cerbo GX' },
  { name: 'Navigation', value: 'Sample make and model' },
  { name: 'Watermaker', value: 'Sample make and model' },
];
