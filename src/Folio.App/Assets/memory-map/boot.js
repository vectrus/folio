import("./map.js").catch((error) => {
  const reason = error && error.message ? error.message : "The 3D map script failed.";
  if (window.chrome && window.chrome.webview) {
    window.chrome.webview.postMessage({ type: "fallback", reason });
  }
});
