import { ApiClient } from './apiClient';
import { Result } from './errors';
import { isArrayOf, isIsoDate, isItemPage, isNonEmptyString, isRecord, ItemPage, JsonNull } from './validation';

/** What the web part renders, whichever API the rows came from. */
export interface DisplayItem {
  id: string;
  title: string;
  updated?: string;
}

export interface Page {
  items: DisplayItem[];
  nextLink?: string;
}

/** One API, described: where its first page is, how to recognise its JSON, and how to read a page. */
export interface ItemSource<TRaw> {
  firstPageUrl: string;
  headers?: Record<string, string>;
  guard: (value: unknown) => value is TRaw;
  toPage: (raw: TRaw) => { items: DisplayItem[]; nextLink?: string | JsonNull };
}

export interface ItemsReader {
  firstPage(signal?: AbortSignal): Promise<Result<Page>>;
  nextPage(nextLink: string, signal?: AbortSignal): Promise<Result<Page>>;
}

// #region trusted-next-link
/**
 * Follows a next link only on the origin of the page that returned it. The SPFx clients attach the
 * user's token or cookies to whatever URL they are given, so a link to another host is refused.
 */
export function trustedNextLink(link: string | JsonNull | undefined, currentUrl: string): Result<string | undefined> {
  if (link === undefined || link === null) {
    return { ok: true, value: undefined };
  }
  let next: URL;
  try {
    next = new URL(link, currentUrl);
  } catch {
    return { ok: false, error: { kind: 'invalidResponse', reason: 'untrustedLink', detail: 'The next link is not a URL.' } };
  }
  if (next.origin !== new URL(currentUrl).origin) {
    return {
      ok: false,
      error: { kind: 'invalidResponse', reason: 'untrustedLink', detail: `The next link points to ${next.origin}.` }
    };
  }
  return { ok: true, value: next.href };
}
// #endregion

// #region items-reader
export function createItemsReader<TRaw>(client: ApiClient, source: ItemSource<TRaw>): ItemsReader {
  const read = async (url: string, signal?: AbortSignal): Promise<Result<Page>> => {
    const result = await client.getJson(url, source.guard, { signal, headers: source.headers });
    if (!result.ok) {
      return result;
    }
    const page = source.toPage(result.value);
    const next = trustedNextLink(page.nextLink, url);
    if (!next.ok) {
      return next;
    }
    return { ok: true, value: { items: page.items, nextLink: next.value } };
  };
  return {
    firstPage: (signal) => read(source.firstPageUrl, signal),
    nextPage: (nextLink, signal) => read(nextLink, signal)
  };
}
// #endregion

function trimSlash(url: string): string {
  return url.replace(/\/+$/, '');
}

// #region demo-api-source
/** The demonstration API, public or protected: same JSON, different client. */
export function demoApiSource(baseUrl: string, path: string, pageSize: number): ItemSource<ItemPage> {
  return {
    firstPageUrl: `${trimSlash(baseUrl)}${path}?pageSize=${pageSize}`,
    guard: isItemPage,
    toPage: (raw) => ({
      items: raw.value.map((item) => ({ id: item.id, title: item.title, updated: item.updated })),
      nextLink: raw.nextLink
    })
  };
}
// #endregion

interface GraphList {
  id: string;
  displayName: string;
  lastModifiedDateTime?: string;
}
interface GraphListPage {
  value: GraphList[];
  '@odata.nextLink'?: string;
}

function isGraphList(value: unknown): value is GraphList {
  return isRecord(value) && isNonEmptyString(value.id) && typeof value.displayName === 'string' &&
    (value.lastModifiedDateTime === undefined || isIsoDate(value.lastModifiedDateTime));
}

export function isGraphListPage(value: unknown): value is GraphListPage {
  return isRecord(value) && isArrayOf(value.value, isGraphList) &&
    (value['@odata.nextLink'] === undefined || isNonEmptyString(value['@odata.nextLink']));
}

/**
 * Microsoft Graph, GET /sites/{site-id}/lists. Delegated, least privileged: Sites.Read.All.
 * The site ID is the composite "hostname,site-collection-id,site-id" that Graph documents.
 */
export function graphListsSource(siteId: string): ItemSource<GraphListPage> {
  return {
    firstPageUrl: `https://graph.microsoft.com/v1.0/sites/${siteId}/lists` +
      '?$select=id,displayName,lastModifiedDateTime',
    guard: isGraphListPage,
    toPage: (raw) => ({
      items: raw.value.map((list) => ({ id: list.id, title: list.displayName, updated: list.lastModifiedDateTime })),
      nextLink: raw['@odata.nextLink']
    })
  };
}

interface SharePointList {
  Id: string;
  Title: string;
  LastItemModifiedDate?: string;
}
interface SharePointListPage {
  value: SharePointList[];
  '@odata.nextLink'?: string;
  'odata.nextLink'?: string;
}

function isSharePointList(value: unknown): value is SharePointList {
  return isRecord(value) && isNonEmptyString(value.Id) && typeof value.Title === 'string' &&
    (value.LastItemModifiedDate === undefined || isIsoDate(value.LastItemModifiedDate));
}

export function isSharePointListPage(value: unknown): value is SharePointListPage {
  return isRecord(value) && isArrayOf(value.value, isSharePointList) &&
    (value['@odata.nextLink'] === undefined || isNonEmptyString(value['@odata.nextLink'])) &&
    (value['odata.nextLink'] === undefined || isNonEmptyString(value['odata.nextLink']));
}

/** SharePoint REST on the current web, through SPHttpClient: no API permission request is involved. */
export function sharePointListsSource(webAbsoluteUrl: string): ItemSource<SharePointListPage> {
  return {
    firstPageUrl: `${trimSlash(webAbsoluteUrl)}/_api/web/lists` +
      '?$select=Id,Title,LastItemModifiedDate&$filter=Hidden%20eq%20false',
    headers: { Accept: 'application/json;odata.metadata=none' },
    guard: isSharePointListPage,
    toPage: (raw) => ({
      items: raw.value.map((list) => ({ id: list.Id, title: list.Title, updated: list.LastItemModifiedDate })),
      // Both spellings are accepted; which one this endpoint returns with this header was not observed here.
      nextLink: raw['@odata.nextLink'] || raw['odata.nextLink']
    })
  };
}
