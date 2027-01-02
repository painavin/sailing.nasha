/*
 * Module Name
 *
 *      inventory-types.ts
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 5
 *
 * Abstract
 *
 *      The inventory contracts, taken from the generated API types.
 *      The generator writes numbers as number | string; narrowed here.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { components } from '../../api/schema';

type Schemas = components['schemas'];

// The generator types every number as number | string; the server sends numbers.
type Narrow<T> = {
  [K in keyof T]: NarrowValue<T[K]>;
};

type NarrowValue<V> = [number] extends [Exclude<V, null | undefined>]
  ? V extends string
    ? never
    : V
  : V extends (infer E)[]
    ? Narrow<E>[]
    : V extends object
      ? Narrow<V>
      : V;

export type InventoryView = 'All' | 'LowStock' | 'ToBuy' | 'RecentlyUsed';

export type KindFilter = 'All' | 'Spare' | 'Tool' | 'Equipment';
export type SpareKind = NonNullable<Schemas['SpareResponse']['kind']>;

export type SpareChange = Narrow<Schemas['SpareChangeResponse']>;
export type Spare = Narrow<Schemas['SpareResponse']>;
export type InventoryCounts = Narrow<Schemas['InventoryCounts']>;
export type InventoryAnswer = Narrow<Schemas['InventoryResponse']>;
export type CreateSpareBody = Narrow<Schemas['CreateSpareRequest']>;
export type UpdateSpareBody = Narrow<Schemas['UpdateSpareRequest']>;
export type UseSpareBody = Narrow<Schemas['UseSpareRequest']>;
export type LinkBody = Schemas['NoteLinkRequest'];
