/*
 * Module Name
 *
 *      ulid.ts
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 5.1
 *
 * Abstract
 *
 *      A ULID for the id of a post the browser has just made: 48 bits of time
 *      then random characters, Crockford base32. Written here because 20 lines
 *      are not worth a dependency (Navin, 2026-12-16).
 *
 * Author
 *
 *      Navin Pai
 *
 */
const ALPHABET = '0123456789ABCDEFGHJKMNPQRSTVWXYZ';
const TIME_CHARS = 10;
const RANDOM_CHARS = 16;

function fillRandom(bytes: Uint8Array<ArrayBuffer>): Uint8Array {
  return crypto.getRandomValues(bytes);
}

export function ulid(
  now: number = Date.now(),
  random: (bytes: Uint8Array<ArrayBuffer>) => Uint8Array = fillRandom,
): string {
  let time = '';
  let rest = Math.floor(now);
  for (let timeIdx = 0; timeIdx < TIME_CHARS; timeIdx += 1) {
    time = ALPHABET.charAt(rest % 32) + time;
    rest = Math.floor(rest / 32);
  }
  let tail = '';
  for (const byte of random(new Uint8Array(RANDOM_CHARS))) {
    tail += ALPHABET.charAt(byte % 32);
  }
  return time + tail;
}
