// Photos of the catalog's cars from Wikimedia Commons, free to use with credit (the authors and licences are in the
// project document). The API has no pictures, so a car's photos are found by its model.
export interface CarPhoto {
  src: string;
}

const photos: { model: RegExp; photos: CarPhoto[] }[] = [
  {
    model: /audi q4/i,
    photos: [
      { src: '/cars/audi-1.jpg' },
      { src: '/cars/audi-2.jpg' },
      { src: '/cars/audi-3.jpg' },
    ],
  },
  {
    model: /porsche taycan/i,
    photos: [
      { src: '/cars/porsche-1.jpg' },
      { src: '/cars/porsche-2.jpg' },
    ],
  },
  {
    model: /tesla model 3/i,
    photos: [
      { src: '/cars/tesla-1.jpg' },
      { src: '/cars/tesla-2.jpg' },
      { src: '/cars/tesla-3.jpg' },
      { src: '/cars/tesla-4.jpg' },
      { src: '/cars/tesla-5.jpg' },
    ],
  },
  {
    model: /(volkswagen|vw) id\.?4/i,
    photos: [
      { src: '/cars/vw-1.jpg' },
    ],
  },
];

/**
 * The photos of a car, the first one the best for a thumbnail; none for a car we have no photos of. With `stock`, one
 * photo per car in stock (each photo is a different car), and one for a car that is out of stock.
 */
export function carPhotos(model: string, stock?: number): CarPhoto[] {
  const all = photos.find((p) => p.model.test(model))?.photos ?? [];
  return stock === undefined ? all : all.slice(0, Math.max(1, stock));
}
