/**
 * Runtime validation of what an API returns. A TypeScript interface describes what we hope arrives;
 * these guards check what did arrive, so a changed or broken API becomes an error the UI can name
 * instead of an `undefined` three components later.
 */

export type JsonRecord = { [key: string]: unknown };

/** JSON has null and no undefined, so a type that describes a JSON body admits null where an API may send it. */
// eslint-disable-next-line @rushstack/no-new-null
export type JsonNull = null;

export function isRecord(value: unknown): value is JsonRecord {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

export function isNonEmptyString(value: unknown): value is string {
  return typeof value === 'string' && value.length > 0;
}

export function isIsoDate(value: unknown): value is string {
  return typeof value === 'string' && /^\d{4}-\d{2}-\d{2}T/.test(value) && !isNaN(Date.parse(value));
}

export function isArrayOf<T>(value: unknown, guard: (item: unknown) => item is T): value is T[] {
  if (!Array.isArray(value)) {
    return false;
  }
  for (let i = 0; i < value.length; i++) {
    if (!guard(value[i])) {
      return false;
    }
  }
  return true;
}

// #region item-guards
/** One item as the demonstration API returns it. */
export interface ApiItem {
  id: string;
  title: string;
  updated: string;
}

/** One page of items, with the absolute URL of the next page when there is one. */
export interface ItemPage {
  value: ApiItem[];
  nextLink?: string | JsonNull;
}

export function isApiItem(value: unknown): value is ApiItem {
  return isRecord(value) && isNonEmptyString(value.id) && typeof value.title === 'string' &&
    isIsoDate(value.updated);
}

export function isItemPage(value: unknown): value is ItemPage {
  return isRecord(value) && isArrayOf(value.value, isApiItem) &&
    (value.nextLink === undefined || value.nextLink === null || isNonEmptyString(value.nextLink));
}
// #endregion
