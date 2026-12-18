/*
 * Module Name
 *
 *      photo-codec.ts
 *
 * Abstract
 *
 *      The browser's half of the photo pipeline: decode with the rotation
 *      applied, draw to a canvas, encode a JPEG.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { DecodedPhoto, PhotoCodec } from './photo';

interface BitmapPhoto extends DecodedPhoto {
  bitmap: ImageBitmap;
}

export const browserCodec: PhotoCodec = {
  decode: async (file) => {
    // from-image: the rotation is applied here, and the EXIF copied back has
    // Orientation reset to 1.
    const bitmap = await createImageBitmap(file, {
      imageOrientation: 'from-image',
    });
    const photo: BitmapPhoto = {
      bitmap,
      width: bitmap.width,
      height: bitmap.height,
    };
    return photo;
  },
  encode: async (photo, width, height, quality) => {
    const { bitmap } = photo as BitmapPhoto;
    const canvas = document.createElement('canvas');
    canvas.width = width;
    canvas.height = height;
    const context = canvas.getContext('2d');
    if (context === null) {
      throw new Error('No canvas.');
    }
    // A PNG's transparent parts would turn black in a JPEG.
    context.fillStyle = '#ffffff';
    context.fillRect(0, 0, width, height);
    context.drawImage(bitmap, 0, 0, width, height);
    return new Promise<Blob>((resolve, reject) => {
      canvas.toBlob(
        (blob) => {
          if (blob?.type === 'image/jpeg') {
            resolve(blob);
          } else {
            reject(new Error('The browser did not make a JPEG.'));
          }
        },
        'image/jpeg',
        quality,
      );
    });
  },
  release: (photo) => {
    (photo as BitmapPhoto).bitmap.close();
  },
};
