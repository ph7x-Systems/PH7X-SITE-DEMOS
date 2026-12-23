/**
 * The 5 x 5 binomial blur as a WebGPU compute shader.
 *
 * One invocation per output pixel. A pixel is one u32 holding R, G, B and A
 * in little-endian order, which is how an RGBA Uint8Array reads as a
 * Uint32Array on every engine that ships WebGPU. Edges are clamped, as
 * padImage replicates them on the CPU, so the output bytes are the same.
 *
 * Every phase is timed separately: getting an adapter and a device, compiling
 * the shader, uploading, computing and reading back. Only the computation is
 * what a GPU is fast at; the rest is the price of asking it.
 */
export const WGSL = /* wgsl */ `
struct Params { width: u32, height: u32 }

@group(0) @binding(0) var<storage, read> src: array<u32>;
@group(0) @binding(1) var<storage, read_write> dst: array<u32>;
@group(0) @binding(2) var<uniform> params: Params;

var<private> B: array<u32, 5> = array<u32, 5>(1u, 4u, 6u, 4u, 1u);

@compute @workgroup_size(8, 8)
fn main(@builtin(global_invocation_id) id: vec3<u32>) {
  let w = params.width;
  let h = params.height;
  if (id.x >= w || id.y >= h) { return; }
  var acc = vec4<u32>(0u);
  for (var ky = 0u; ky < 5u; ky++) {
    let sy = u32(clamp(i32(id.y) + i32(ky) - 2, 0, i32(h) - 1));
    for (var kx = 0u; kx < 5u; kx++) {
      let sx = u32(clamp(i32(id.x) + i32(kx) - 2, 0, i32(w) - 1));
      let p = src[sy * w + sx];
      let c = vec4<u32>(p & 0xffu, (p >> 8u) & 0xffu, (p >> 16u) & 0xffu, p >> 24u);
      acc += c * (B[ky] * B[kx]);
    }
  }
  let o = (acc + vec4<u32>(128u)) >> vec4<u32>(8u);
  dst[id.y * w + id.x] = o.x | (o.y << 8u) | (o.z << 16u) | (o.w << 24u);
}
`;

export class GpuUnavailable extends Error {}

const now = () => performance.now();

/** Request an adapter and a device, and compile the pipeline. Throws GpuUnavailable with the reason. */
export async function createGpuBlur(gpu = globalThis.navigator?.gpu) {
  // #region gpu-adapter-and-device
  if (!gpu) throw new GpuUnavailable('navigator.gpu is not defined in this context');
  const t0 = now();
  const adapter = await gpu.requestAdapter();
  if (!adapter) throw new GpuUnavailable('requestAdapter() returned no adapter');
  const t1 = now();
  const timestamps = adapter.features.has('timestamp-query');
  const limits = {
    maxStorageBufferBindingSize: adapter.limits.maxStorageBufferBindingSize,
    maxBufferSize: adapter.limits.maxBufferSize,
  };
  const device = await adapter.requestDevice({
    requiredFeatures: timestamps ? ['timestamp-query'] : [],
    requiredLimits: limits,
  });
  const t2 = now();
  // #endregion
  let lost = null;
  device.lost.then((info) => { lost = info; });
  device.pushErrorScope('validation');
  const module = device.createShaderModule({ code: WGSL });
  const info = await module.getCompilationInfo();
  const errors = info.messages.filter((m) => m.type === 'error');
  if (errors.length) throw new Error('WGSL: ' + errors.map((m) => m.message).join('; '));
  const pipeline = await device.createComputePipelineAsync({ layout: 'auto', compute: { module, entryPoint: 'main' } });
  const error = await device.popErrorScope();
  if (error) throw new Error('WebGPU: ' + error.message);
  const t3 = now();

  const about = adapter.info ?? {};
  return {
    timestamps,
    limits: { ...limits },
    // Which adapter answered: a software fallback runs the shader on the CPU.
    adapter: {
      vendor: about.vendor ?? '',
      architecture: about.architecture ?? '',
      description: about.description ?? '',
      fallback: about.isFallbackAdapter ?? adapter.isFallbackAdapter ?? null,
    },
    setup: { adapterMs: t1 - t0, deviceMs: t2 - t1, pipelineMs: t3 - t2 },
    get lost() { return lost; },

    /** Blur `src` `passes` times. Returns the bytes and the duration of each phase. */
    async run(src, width, height, passes = 1) {
      const size = width * height * 4;
      if (size > device.limits.maxStorageBufferBindingSize) {
        throw new GpuUnavailable(`An image of ${size} bytes exceeds this device's storage binding limit`);
      }
      const usage = GPUBufferUsage.STORAGE | GPUBufferUsage.COPY_SRC | GPUBufferUsage.COPY_DST;
      const a = device.createBuffer({ size, usage });
      const b = device.createBuffer({ size, usage });
      const params = device.createBuffer({ size: 16, usage: GPUBufferUsage.UNIFORM | GPUBufferUsage.COPY_DST });
      const readback = device.createBuffer({ size, usage: GPUBufferUsage.MAP_READ | GPUBufferUsage.COPY_DST });
      const query = timestamps ? device.createQuerySet({ type: 'timestamp', count: 2 }) : null;
      const resolved = timestamps ? device.createBuffer({ size: 16, usage: GPUBufferUsage.QUERY_RESOLVE | GPUBufferUsage.COPY_SRC }) : null;
      const stamps = timestamps ? device.createBuffer({ size: 16, usage: GPUBufferUsage.MAP_READ | GPUBufferUsage.COPY_DST }) : null;
      try {
        const u0 = now();
        device.queue.writeBuffer(params, 0, new Uint32Array([width, height, 0, 0]));
        device.queue.writeBuffer(a, 0, src.buffer, src.byteOffset, size);
        await device.queue.onSubmittedWorkDone();
        const u1 = now();

        const layout = pipeline.getBindGroupLayout(0);
        const group = (from, to) => device.createBindGroup({ layout, entries: [
          { binding: 0, resource: { buffer: from } },
          { binding: 1, resource: { buffer: to } },
          { binding: 2, resource: { buffer: params } },
        ] });
        const groups = [group(a, b), group(b, a)];
        const encoder = device.createCommandEncoder();
        for (let i = 0; i < passes; i++) {
          const timestampWrites = query && (i === 0 || i === passes - 1) ? {
            querySet: query,
            ...(i === 0 ? { beginningOfPassWriteIndex: 0 } : {}),
            ...(i === passes - 1 ? { endOfPassWriteIndex: 1 } : {}),
          } : undefined;
          const pass = encoder.beginComputePass(timestampWrites ? { timestampWrites } : {});
          pass.setPipeline(pipeline);
          pass.setBindGroup(0, groups[i % 2]);
          pass.dispatchWorkgroups(Math.ceil(width / 8), Math.ceil(height / 8));
          pass.end();
        }
        if (query) {
          encoder.resolveQuerySet(query, 0, 2, resolved, 0);
          encoder.copyBufferToBuffer(resolved, 0, stamps, 0, 16);
        }
        device.queue.submit([encoder.finish()]);
        await device.queue.onSubmittedWorkDone();
        const c1 = now();

        const result = passes % 2 ? b : a;
        const copy = device.createCommandEncoder();
        copy.copyBufferToBuffer(result, 0, readback, 0, size);
        device.queue.submit([copy.finish()]);
        await readback.mapAsync(GPUMapMode.READ);
        const data = new Uint8Array(readback.getMappedRange().slice(0));
        readback.unmap();
        const r1 = now();

        let gpuMs = null;
        if (stamps) {
          await stamps.mapAsync(GPUMapMode.READ);
          const [begin, end] = new BigInt64Array(stamps.getMappedRange());
          gpuMs = end > begin ? Number(end - begin) / 1e6 : null;
          stamps.unmap();
        }
        if (lost) throw new Error('The GPU device was lost: ' + lost.message);
        return { data, uploadMs: u1 - u0, computeMs: c1 - u1, readbackMs: r1 - c1, gpuMs };
      } finally {
        for (const buffer of [a, b, params, readback, resolved, stamps]) buffer?.destroy();
        query?.destroy();
      }
    },

    destroy() { device.destroy(); },
  };
}
