# Chrome Extension + Native Messaging Bridge (Optional)

1. Open `chrome://extensions`, enable **Developer mode**, and click **Load unpacked** → select this `extension/` folder.
2. Copy the generated **Extension ID** from `chrome://extensions`.
3. Edit `extension/native-host/com.wvrl.bridge.json` and replace `REPLACE_WITH_YOUR_EXTENSION_ID` with your Extension ID.
4. Register the Native Messaging host for Current User:
   ```powershell
   New-Item -Path "HKCU:\Software\Google\Chrome\NativeMessagingHosts\com.wvrl.bridge" -Force | Out-Null
   Set-ItemProperty -Path "HKCU:\Software\Google\Chrome\NativeMessagingHosts\com.wvrl.bridge" -Name "(Default)" -Value "D:\VSCodeProjects\ch-codetantra\WindowsVisibilityResearchLab\extension\native-host\com.wvrl.bridge.json"
   ```
5. Click the extension icon in Chrome → **Capture Page + Screenshot**, then select **Chrome Extension** in Windows Visibility Research Lab.

To remove: delete the registry key `HKCU:\Software\Google\Chrome\NativeMessagingHosts\com.wvrl.bridge` and remove the unpacked extension from `chrome://extensions`.
