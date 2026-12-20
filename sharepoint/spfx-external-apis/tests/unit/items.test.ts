// Unit tests, simulated responses: next links, the items reader, and the Graph and SharePoint page parsers.

import { describe, test } from 'node:test';
import assert from 'node:assert/strict';
import { ApiClient } from '../../src/services/apiClient';
import {
  createItemsReader, demoApiSource, graphListsSource, isGraphListPage, isSharePointListPage,
  sharePointListsSource, trustedNextLink
} from '../../src/services/items';
import { json, scripted } from '../support/fakes';

const BASE = 'https://api.example.org';
const item = (id: string): object => ({ id, title: `Item ${id}`, updated: '2026-12-01T09:00:00.000Z' });

describe('trustedNextLink', () => {
  test('accepts a link on the same origin and returns it absolute', () => {
    assert.deepEqual(trustedNextLink(`${BASE}/api/items?page=2`, `${BASE}/api/items`),
      { ok: true, value: `${BASE}/api/items?page=2` });
  });

  test('resolves a relative link against the page that returned it', () => {
    assert.deepEqual(trustedNextLink('/api/items?page=2', `${BASE}/api/items?page=1`),
      { ok: true, value: `${BASE}/api/items?page=2` });
  });

  test('treats no link as the last page', () => {
    assert.deepEqual(trustedNextLink(undefined, `${BASE}/api/items`), { ok: true, value: undefined });
    assert.deepEqual(trustedNextLink(null, `${BASE}/api/items`), { ok: true, value: undefined });
  });

  test('refuses a link to another origin, where the client would carry the token', () => {
    const result = trustedNextLink('https://other.example.org/api/items?page=2', `${BASE}/api/items`);
    assert.equal(!result.ok && result.error.kind === 'invalidResponse' && result.error.reason, 'untrustedLink');
  });

  test('refuses a downgrade from https to http on the same host', () => {
    const result = trustedNextLink('http://api.example.org/api/items?page=2', `${BASE}/api/items`);
    assert.equal(result.ok, false);
  });
});

describe('createItemsReader', () => {
  test('reads the first page, then follows the next link it was given', async () => {
    const { transport, calls } = scripted(
      json(200, { value: [item('1'), item('2')], nextLink: `${BASE}/api/items?pageSize=2&page=2` }),
      json(200, { value: [item('3')] })
    );
    const reader = createItemsReader(new ApiClient(transport, { timeoutMs: 1000 }), demoApiSource(`${BASE}/`, '/api/items', 2));
    const first = await reader.firstPage();
    assert.ok(first.ok);
    assert.deepEqual(first.value.items.map((i) => i.id), ['1', '2']);
    assert.equal(calls[0].url, `${BASE}/api/items?pageSize=2`);
    const second = await reader.nextPage(first.value.nextLink!);
    assert.ok(second.ok);
    assert.deepEqual(second.value, { items: [{ id: '3', title: 'Item 3', updated: '2026-12-01T09:00:00.000Z' }], nextLink: undefined });
  });

  test('turns a foreign next link into an error instead of a page', async () => {
    const { transport } = scripted(json(200, { value: [item('1')], nextLink: 'https://other.example.org/x' }));
    const reader = createItemsReader(new ApiClient(transport, { timeoutMs: 1000 }), demoApiSource(BASE, '/api/items', 1));
    const result = await reader.firstPage();
    assert.equal(!result.ok && result.error.kind === 'invalidResponse' && result.error.reason, 'untrustedLink');
  });

  test('sends the source headers, such as the OData metadata level for SharePoint', async () => {
    const { transport, calls } = scripted(json(200, { value: [] }));
    const reader = createItemsReader(new ApiClient(transport, { timeoutMs: 1000 }),
      sharePointListsSource('https://contoso.sharepoint.com/sites/dev/'));
    await reader.firstPage();
    assert.equal(calls[0].headers?.Accept, 'application/json;odata.metadata=none');
    assert.equal(calls[0].url,
      'https://contoso.sharepoint.com/sites/dev/_api/web/lists?$select=Id,Title,LastItemModifiedDate&$filter=Hidden%20eq%20false');
  });
});

describe('Graph and SharePoint page parsers', () => {
  test('reads a Graph lists page and its @odata.nextLink', () => {
    const raw = {
      value: [{ id: 'b0000000-0000-0000-0000-000000000000', displayName: 'Documents', lastModifiedDateTime: '2026-12-01T09:00:00Z' }],
      '@odata.nextLink': 'https://graph.microsoft.com/v1.0/sites/x/lists?$skiptoken=abc'
    };
    assert.ok(isGraphListPage(raw));
    const page = graphListsSource('contoso.sharepoint.com,1,2').toPage(raw);
    assert.equal(page.items[0].title, 'Documents');
    assert.equal(page.nextLink, raw['@odata.nextLink']);
  });

  test('builds the Graph URL from the composite site ID', () => {
    assert.equal(graphListsSource('contoso.sharepoint.com,a,b').firstPageUrl,
      'https://graph.microsoft.com/v1.0/sites/contoso.sharepoint.com,a,b/lists?$select=id,displayName,lastModifiedDateTime');
  });

  test('refuses a Graph page whose items lack an id', () => {
    assert.equal(isGraphListPage({ value: [{ displayName: 'Documents' }] }), false);
  });

  test('reads a SharePoint lists page with either spelling of the next link', () => {
    const source = sharePointListsSource('https://contoso.sharepoint.com/sites/dev');
    const list = { Id: '00000000-0000-0000-0000-000000000000', Title: 'Documents', LastItemModifiedDate: '2026-12-01T09:00:00Z' };
    const v4 = { value: [list], '@odata.nextLink': 'https://contoso.sharepoint.com/sites/dev/_api/web/lists?$skiptoken=1' };
    const v3 = { value: [list], 'odata.nextLink': 'https://contoso.sharepoint.com/sites/dev/_api/web/lists?$skiptoken=2' };
    assert.ok(isSharePointListPage(v4) && isSharePointListPage(v3));
    assert.equal(source.toPage(v4).nextLink, v4['@odata.nextLink']);
    assert.equal(source.toPage(v3).nextLink, v3['odata.nextLink']);
  });

  test('refuses a SharePoint page with an unreadable date', () => {
    assert.equal(isSharePointListPage({ value: [{ Id: '1', Title: 'Documents', LastItemModifiedDate: 'yesterday' }] }), false);
  });
});
