// Sends a zip of a world to the panel's upload endpoint as the request's body, straight
// from the browser: a world can be gigabytes, which Blazor's connection should not carry.
// WorldUpload.razor calls it; WorldUploadScript.cs has what it answers.

const sending = new WeakMap();

// Progress goes to the page at most this often, so a fast upload does not flood the connection.
const progressEvery = 250;

/** The file chosen in the input, as its name and size, or null if there is none. */
export function chosen(input) {
  const file = input.files?.[0];
  return file ? { name: file.name, size: file.size } : null;
}

/**
 * Sends the file chosen in the input, telling the component how much has gone with its
 * Progress method. Resolves once the panel has answered, or the upload ended without an
 * answer, with how it ended: answered (with the status and, if the panel refused it, why),
 * signedOut, broken or cancelled.
 */
export function upload(input, url, tokenHeader, token, component) {
  const file = input.files?.[0];
  if (!file) {
    return Promise.resolve({ outcome: "broken", status: 0, message: null });
  }

  return new Promise(resolve => {
    const request = new XMLHttpRequest();
    sending.set(input, request);

    let told = 0;
    request.upload.onprogress = event => {
      const now = performance.now();
      if (now - told >= progressEvery || event.loaded === event.total) {
        told = now;
        // The component may be gone by now, as when its dialog closed; then nobody listens.
        component.invokeMethodAsync("Progress", event.loaded).catch(() => { });
      }
    };

    const end = outcome => {
      sending.delete(input);
      resolve({ outcome, status: request.status, message: outcome === "answered" ? reasonOf(request) : null });
    };

    // Someone no longer signed in is sent to sign in, which the request follows.
    request.onload = () => end(new URL(request.responseURL).pathname === new URL(url, document.baseURI).pathname ? "answered" : "signedOut");
    request.onerror = () => end("broken");
    request.onabort = () => end("cancelled");

    request.open("POST", url);
    request.setRequestHeader(tokenHeader, token);
    request.send(file);
  });
}

/** Stops sending the file chosen in the input, if it is being sent. */
export function cancel(input) {
  sending.get(input)?.abort();
}

// The panel says why it refused an upload as JSON: { "message": "…" }.
function reasonOf(request) {
  try {
    return JSON.parse(request.responseText)?.message ?? null;
  } catch {
    return null;
  }
}
