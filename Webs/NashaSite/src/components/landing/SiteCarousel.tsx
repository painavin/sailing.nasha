/*
 * Module Name
 *
 *      SiteCarousel.tsx
 *
 * Reference
 *
 *      docs/architecture/site/public-files-site.md section 3
 *      docs/architecture/site/public-files.md section 5.1
 *
 * Abstract
 *
 *      The Our story photo box. The page draws the built-in photo as this
 *      island's children; when the `our-story/` folder of the site container
 *      has images, they are drawn over it in a Swiper coverflow that turns by
 *      itself.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useEffect, useState, type ReactNode } from 'react';
import type { Swiper as SwiperInstance } from 'swiper';
import {
  A11y,
  Autoplay,
  EffectCoverflow,
  Keyboard,
  Pagination,
} from 'swiper/modules';
import { Swiper, SwiperSlide } from 'swiper/react';
import 'swiper/css';
import 'swiper/css/a11y';
import 'swiper/css/effect-coverflow';
import 'swiper/css/pagination';
import './SiteCarousel.css';
import {
  describePhoto,
  isImageName,
  publicFiles,
  type PublicFile,
} from '../../lib/public-files';

export const SLIDE_MS = 5000;
const FOLDER = 'our-story';
const REDUCED_MOTION = '(prefers-reduced-motion: reduce)';

// The first photo that loads, so nothing replaces the built-in photo until
// there is something to show.
function loadable(photo: PublicFile): Promise<boolean> {
  return new Promise((resolve) => {
    const probe = new Image();
    probe.onload = () => {
      resolve(true);
    };
    probe.onerror = () => {
      resolve(false);
    };
    probe.src = photo.url;
  });
}

async function firstLoadable(photos: PublicFile[]): Promise<PublicFile[]> {
  for (let photoIdx = 0; photoIdx < photos.length; photoIdx += 1) {
    const photo = photos[photoIdx];
    if (photo !== undefined && (await loadable(photo))) {
      return photos.slice(photoIdx);
    }
  }
  return [];
}

function useReducedMotion(): boolean {
  const [reduced, setReduced] = useState(false);
  useEffect(() => {
    const query = window.matchMedia(REDUCED_MOTION);
    const update = () => {
      setReduced(query.matches);
    };
    update();
    query.addEventListener('change', update);
    return () => {
      query.removeEventListener('change', update);
    };
  }, []);
  return reduced;
}

export default function SiteCarousel({ children }: { children?: ReactNode }) {
  const [photos, setPhotos] = useState<PublicFile[]>([]);
  const [swiper, setSwiper] = useState<SwiperInstance | null>(null);
  const [paused, setPaused] = useState(false);
  const [focusInside, setFocusInside] = useState(false);
  const reduced = useReducedMotion();

  useEffect(() => {
    let gone = false;
    void publicFiles('site', FOLDER)
      .then((files) =>
        firstLoadable(files.filter((file) => isImageName(file.name))),
      )
      .then((usable) => {
        if (!gone) {
          setPhotos(usable);
        }
      });
    return () => {
      gone = true;
    };
  }, []);

  const many = photos.length > 1;
  // Pause, focus anywhere inside and reduced motion each stop the turning.
  const turning = many && !reduced && !paused && !focusInside;
  useEffect(() => {
    // With reduced motion the Autoplay module is not loaded, so there is
    // nothing to start or stop.
    if (swiper === null || swiper.destroyed || reduced) {
      return;
    }
    if (turning) {
      swiper.autoplay.start();
    } else {
      swiper.autoplay.stop();
    }
  }, [swiper, turning, reduced]);

  // A photo that fails after the first is dropped.
  const drop = (name: string) => {
    setPhotos((all) => all.filter((photo) => photo.name !== name));
  };

  // Coverflow needs a photo on each side: a loop from three photos, a rewind
  // for two, nothing for one.
  const loop = photos.length >= 3;

  return (
    <div className="relative overflow-hidden rounded-3xl lg:col-span-7">
      {children}
      {photos.length > 0 && (
        <div
          className="our-story-carousel absolute inset-0"
          onFocus={() => {
            setFocusInside(true);
          }}
          onBlur={(event) => {
            if (!event.currentTarget.contains(event.relatedTarget)) {
              setFocusInside(false);
            }
          }}
        >
          <Swiper
            // A new set of modules when the motion setting changes, so nothing
            // keeps animating.
            key={`${String(reduced)}-${String(photos.length)}`}
            onSwiper={setSwiper}
            modules={
              reduced
                ? [A11y, Keyboard, Pagination]
                : [A11y, Autoplay, EffectCoverflow, Keyboard, Pagination]
            }
            {...(reduced
              ? { speed: 0, slidesPerView: 1 }
              : {
                  effect: 'coverflow',
                  slidesPerView: 'auto',
                  coverflowEffect: {
                    rotate: 38,
                    stretch: 0,
                    depth: 140,
                    modifier: 1,
                    slideShadows: true,
                  },
                  autoplay: { delay: SLIDE_MS, disableOnInteraction: false },
                })}
            centeredSlides
            loop={loop}
            rewind={!loop && many}
            allowTouchMove={many}
            keyboard={{ enabled: true, onlyInViewport: true }}
            pagination={many ? { clickable: true } : false}
            a11y={{
              containerRoleDescriptionMessage: 'carousel',
              containerMessage: 'Photos of Navin and Shannon',
              slideLabelMessage: 'Photo {{index}} of {{slidesLength}}',
            }}
            className="h-full"
          >
            {photos.map((photo) => (
              <SwiperSlide
                key={photo.name}
                className={
                  reduced
                    ? 'our-story-slide our-story-slide-full'
                    : 'our-story-slide'
                }
              >
                <img
                  src={photo.url}
                  alt={describePhoto(photo.name)}
                  onError={() => {
                    drop(photo.name);
                  }}
                  className="h-full w-full object-cover object-[50%_40%]"
                />
              </SwiperSlide>
            ))}
          </Swiper>
          {many && !reduced && (
            <button
              type="button"
              onClick={() => {
                setPaused((value) => !value);
              }}
              className="absolute top-3 right-3 z-20 inline-flex min-h-11 cursor-pointer items-center rounded-full border border-line bg-surface px-4 text-sm font-semibold text-ink shadow-sm"
            >
              {paused ? 'Play photos' : 'Pause photos'}
            </button>
          )}
        </div>
      )}
    </div>
  );
}
