const HOST_NAME = "com.wvrl.bridge";

document.getElementById("captureBtn").addEventListener("click", async () => {
  const statusEl = document.getElementById("status");
  statusEl.textContent = "Capturing active tab...";

  try {
    const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
    if (!tab || !tab.id) {
      statusEl.textContent = "No active tab found.";
      return;
    }

    const [{ result }] = await chrome.scripting.executeScript({
      target: { tabId: tab.id },
      func: () => {
        const title = document.title || "";
        const url = location.href || "";
        const text = (document.body && document.body.innerText) ? document.body.innerText.trim() : "";
        let editorCode = "";
        try {
          if (window.monaco && monaco.editor && monaco.editor.getModels) {
            editorCode = monaco.editor.getModels().map(m => m.getValue()).join("\n---\n");
          } else if (document.querySelector(".CodeMirror")?.CodeMirror) {
            editorCode = document.querySelector(".CodeMirror").CodeMirror.getValue();
          } else if (document.querySelector(".cm-content")) {
            editorCode = document.querySelector(".cm-content").innerText;
          }
        } catch {}
        const combined = editorCode ? `${text}\n\n\`\`\`\n${editorCode}\n\`\`\`` : text;
        return { title, url, text: combined.slice(0, 14000) };
      }
    });

    const screenshotDataUrl = await chrome.tabs.captureVisibleTab(tab.windowId, { format: "png" });
    const payload = { ...result, screenshotDataUrl };

    chrome.runtime.sendNativeMessage(HOST_NAME, payload, (response) => {
      if (chrome.runtime.lastError) {
        statusEl.textContent = "Native host error: " + chrome.runtime.lastError.message;
      } else {
        statusEl.textContent = "Sent to Visibility Lab (" + result.text.length + " chars).";
      }
    });
  } catch (err) {
    statusEl.textContent = "Error: " + err.message;
  }
});
