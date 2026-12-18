/*
 * Module Name
 *
 *      photo-messages.ts
 *
 * Abstract
 *
 *      What a person is told about a photo that can't be used; apart from
 *      photo.ts so the form needn't load the pipeline to show it.
 *
 * Author
 *
 *      Navin Pai
 *
 */
export const UNREADABLE_PHOTO = 'This photo can’t be read. Choose a JPEG.';
export const TOO_LARGE_PHOTO =
  'This photo is still too large after shrinking. Choose another one.';
export const EXIF_KEPT_FAILED =
  'The photo’s location details couldn’t be kept, so it will be sent without them.';
export const PHOTO_LOCATION_REMOVED = 'Location data removed.';
export const PHOTO_LOCATION_KEPT = 'Location data kept in the photo.';
