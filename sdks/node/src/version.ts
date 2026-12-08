/** SDK version; kept equal to `sdks/VERSION` (a unit test asserts it). */
export const SDK_VERSION = '1.3.0';
/** Default `User-Agent` of every request: `vinoc-omni-node/<version>`. */
export const USER_AGENT = `vinoc-omni-node/${SDK_VERSION}`;
/** Default API base URL (the spec's `servers[0].url`). */
export const DEFAULT_BASE_URL = 'https://omni.vinoc.mx/api/v1';
