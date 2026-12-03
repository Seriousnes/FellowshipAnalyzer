// The runtime's bundle on the site: one gzipped tar of every file the .NET runtime takes as bytes (the assemblies, the
// native runtime, the ICU data), written by src/FellowshipAnalyzer.Tools/bundle-browser-app.cs and named
// fellowshipanalyzer.<SHA-256 of the file>.tar.gz. js/splash.js downloads it, unpacks it and hands its files to the runtime.

const ReportedHeaders = ['age', 'x-cache', 'x-amz-cf-id', 'x-amz-cf-pop', 'etag', 'last-modified', 'content-length'];

/**
 * A bundle that did not load. `kind` is 'unreachable' (no answer, or a download that stopped), 'status' (an answer other
 * than the file: `answer.code`) or 'damaged' (bytes that are not the named bundle).
 */
export class BundleError extends Error {
  constructor(kind, message, address, answer, detail = []) {
    super(message);
    this.name = 'BundleError';
    this.kind = kind;
    this.address = address;
    this.answer = answer;
    this.detail = detail;
  }
}

/**
 * Downloads, checks and unpacks the bundle at `address`: a Map of each file's path under _framework to its bytes.
 * `cache` is the request's cache mode. The download's SHA-256 is checked against the one in the bundle's name, and
 * `progress` hears the bytes so far and the bytes in all (null when the server does not say).
 */
export async function loadBundle(address, { cache = 'default', progress } = {}) {
  let response;
  try {
    response = await fetch(address, { cache });
  } catch (e) {
    throw new BundleError('unreachable', String(e?.message ?? e), address, null);
  }
  const answer = {
    code: response.status,
    status: `${response.status} ${response.statusText}`.trim(),
    headers: ReportedHeaders.filter(h => response.headers.has(h)).map(h => `${h}: ${response.headers.get(h)}`),
  };
  if (!response.ok) throw new BundleError('status', `The server answered ${answer.status}.`, address, answer);

  let bytes;
  try {
    bytes = await read(response, progress);
  } catch (e) {
    throw new BundleError('unreachable', String(e?.message ?? e), address, answer);
  }
  const named = /fellowshipanalyzer\.([0-9a-f]{64})\.tar\.gz$/.exec(new URL(address, location.href).pathname)?.[1];
  if (named && crypto.subtle) {
    const hash = hex(await crypto.subtle.digest('SHA-256', bytes));
    if (hash !== named) {
      throw new BundleError('damaged', 'The download is not the named bundle.', address, answer,
        [`Named SHA-256: ${named}`, `Downloaded SHA-256: ${hash}`, `Downloaded bytes: ${bytes.length}`]);
    }
  }
  let files;
  try {
    files = await untar(new Blob([bytes]).stream().pipeThrough(new DecompressionStream('gzip')));
  } catch (e) {
    throw new BundleError('damaged', `The bundle did not unpack: ${e?.message ?? e}`, address, answer);
  }
  if (files.size === 0) throw new BundleError('damaged', 'The bundle has no files.', address, answer);
  return files;
}

/**
 * The bytes of the file at `defaultUri` in an unpacked bundle, as a Response the runtime takes; undefined when the
 * bundle does not have it.
 */
export function bundledResponse(files, name, defaultUri) {
  const path = /(?:^|\/)_framework\/([^?#]+)/.exec(String(defaultUri))?.[1] ?? name;
  const bytes = files.get(decodeURIComponent(path));
  if (bytes == null) return undefined;
  const contentType = path.endsWith('.wasm') ? 'application/wasm' : 'application/octet-stream';
  return new Response(bytes, { headers: { 'Content-Type': contentType } });
}

async function read(response, progress) {
  const total = Number(response.headers.get('content-length')) || null;
  const reader = response.body.getReader();
  const chunks = [];
  let length = 0;
  for (;;) {
    const { done, value } = await reader.read();
    if (done) break;
    chunks.push(value);
    length += value.length;
    progress?.(length, total);
  }
  const bytes = new Uint8Array(length);
  let at = 0;
  for (const chunk of chunks) {
    bytes.set(chunk, at);
    at += chunk.length;
  }
  return bytes;
}

function hex(buffer) {
  return [...new Uint8Array(buffer)].map(b => b.toString(16).padStart(2, '0')).join('');
}

async function untar(stream) {
  const files = new Map();
  const reader = stream.getReader();
  const header = new Uint8Array(512);
  let headerFill = 0;
  let file = null;
  let fileFill = 0;
  let skip = 0;
  for (;;) {
    const { done, value } = await reader.read();
    if (done) break;
    let at = 0;
    while (at < value.length) {
      const left = value.length - at;
      if (skip > 0) {
        const n = Math.min(skip, left);
        skip -= n;
        at += n;
      } else if (file != null) {
        const n = Math.min(file.length - fileFill, left);
        file.set(value.subarray(at, at + n), fileFill);
        fileFill += n;
        at += n;
        if (fileFill === file.length) {
          skip = (512 - file.length % 512) % 512;
          file = null;
        }
      } else {
        const n = Math.min(512 - headerFill, left);
        header.set(value.subarray(at, at + n), headerFill);
        headerFill += n;
        at += n;
        if (headerFill < 512) continue;
        headerFill = 0;
        const name = field(header, 0, 100);
        if (name === '') continue;
        const size = parseInt(field(header, 124, 12), 8) || 0;
        const kind = header[156];
        if (kind === 0x30 || kind === 0) {
          const prefix = field(header, 345, 155);
          file = new Uint8Array(size);
          fileFill = 0;
          files.set(prefix ? `${prefix}/${name}` : name, file);
          if (size === 0) file = null;
        } else {
          skip = Math.ceil(size / 512) * 512;
        }
      }
    }
  }
  if (file != null || headerFill > 0) throw new Error('The tar ends inside a file.');
  return files;
}

function field(header, start, length) {
  let end = start;
  while (end < start + length && header[end] !== 0) end++;
  return new TextDecoder().decode(header.subarray(start, end)).trim();
}
