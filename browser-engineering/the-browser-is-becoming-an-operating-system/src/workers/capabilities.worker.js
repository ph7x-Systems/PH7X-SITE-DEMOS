/**
 * Some interfaces exist only inside a worker (FileSystemSyncAccessHandle is
 * exposed to dedicated workers alone), and some exist in a window but not in
 * a worker. The inspector asks here rather than inferring one from the other.
 */
self.onmessage = async () => {
  const result = {
    webAssembly: typeof WebAssembly === 'object',
    indexedDB: typeof indexedDB === 'object' && indexedDB !== null,
    offscreenCanvas: typeof OffscreenCanvas === 'function',
    syncAccessHandle: typeof FileSystemSyncAccessHandle === 'function',
    webgpu: typeof navigator === 'object' && 'gpu' in navigator,
    sharedArrayBuffer: typeof SharedArrayBuffer === 'function',
    crossOriginIsolated: self.crossOriginIsolated === true,
  };
  // OPFS from a worker: the directory handle and a synchronous handle on a scratch file, then removed.
  result.syncAccessHandleWorks = false;
  if (result.syncAccessHandle && navigator.storage?.getDirectory) {
    let root;
    try {
      root = await navigator.storage.getDirectory();
      const file = await root.getFileHandle('ph7x-capability-probe', { create: true });
      const handle = await file.createSyncAccessHandle();
      handle.write(new Uint8Array([1, 2, 3]), { at: 0 });
      result.syncAccessHandleWorks = handle.getSize() === 3;
      handle.close();
    } catch (error) {
      result.syncAccessHandleError = String(error?.name ?? error);
    } finally {
      try { await root?.removeEntry('ph7x-capability-probe'); } catch { /* nothing was created */ }
    }
  }
  postMessage(result);
};
