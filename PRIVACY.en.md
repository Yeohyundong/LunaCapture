# LunaCapture Privacy Policy

[한국어](PRIVACY.md)

Effective December 25, 2026

LunaCapture does not send your captures, recordings or edits anywhere. It needs no account and collects no usage statistics or advertising data. We receive personal information only when you choose to send feedback from the app.

This is a translation of the [Korean policy](PRIVACY.md). Both describe the same practices.

## When you send feedback

When you press **Write** in **Please fix this!**, a Google Form opens in your browser. When you press **Submit** in the form, the following is sent.

| Item | Why | How long we keep it |
| --- | --- | --- |
| What you wrote | To fix problems and improve features | 1 year from receipt |
| Email for a reply (optional) | To reply to your feedback | 1 year from receipt |
| App version, time received | To look into the problem | 1 year from receipt |

- You can send feedback without signing in to Google and without an email address. The app version is filled in for you and you can remove it. If you never send any, every feature still works.
- Pictures, error logs and settings are never attached automatically. An error log is sent only if you press **Copy error log** and paste it into your message yourself. Your user folder name is hidden when the log is copied, but please check the text before you send it.
- Please do not write sensitive information such as passwords or national ID numbers.
- Only the developer can read feedback. It is never sold or used for advertising.
- Feedback is stored in Google Forms. Your information may be stored on servers outside your country, including outside the Republic of Korea, and connection details from opening the form are handled under the [Google Privacy Policy](https://policies.google.com/privacy?hl=en). If you do not want this, please do not send feedback.

The developer deletes feedback older than 1 year by hand.

Version 1.4.16 and earlier send feedback inside the app instead of through the form. That feedback is stored with OpenAI's web hosting service (ChatGPT Sites) and a Cloudflare database, and a request number and a hash made from the date and your IP address are used to avoid duplicates and block excessive sending. The hash is deleted when new feedback arrives after at least a day has passed, and the feedback after 1 year.

## When the app connects to the internet

The app connects to the services below to download files. They may receive connection details such as your IP address and the app version. The developer does not receive these connection records.

| Service | When | How to turn it off |
| --- | --- | --- |
| [GitHub](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement) | The installed app checks for updates at startup and every 4 hours. Also the first time you use background removal or image enhancement | For update checks, turn off Settings → System → Update automatically. For photo tools, cancel at the download prompt |
| [Hugging Face](https://huggingface.co/privacy) | The first time you use background removal or image enhancement in version 1.4.13 or earlier | Cancel at the download prompt |

If you installed the app from Microsoft Store, the app does not check for updates itself. [Microsoft Store](https://privacy.microsoft.com/en-us/privacystatement) handles them. The app then connects to GitHub only the first time you use background removal or image enhancement.

Background removal and image enhancement run on your PC.

## What is stored on your PC

Capture history, saved files, settings and error logs are stored only on your PC. Error logs may contain file paths.

- **Capture history:** The unedited original and your edits are kept, up to 100 items by default. Originals that have an edited version do not count toward this number and are not deleted automatically while the edited version exists. Even if you crop an image, the part you cut off stays on your PC until you delete the original from the history. You can change the number or turn history off in Settings, and delete items in the capture history window.
- **Uninstalling:** Settings and capture history are kept by default. You can choose to delete them in the uninstall window. Images and videos you saved separately are not deleted.
- **If you installed from Microsoft Store:** Windows deletes your settings, capture history and error logs when you uninstall the app. If you also used, or first used, the version from GitHub, settings and history in the earlier folder may remain. Images and videos you saved separately stay.

## Asking to see or delete your feedback

To see, correct or delete feedback you sent, write to us through **Please fix this!** in the app, giving the email address you used and what you need. We reply to that address to confirm it is you, then handle the request. If you sent feedback without an email address, we may not be able to find it because we cannot tell who sent it.

## Contact and changes

- Privacy contact: the [LunaCapture](https://github.com/Yeohyundong/LunaCapture) developer
- When this policy changes, we update this document and its effective date. Earlier versions are in the [change history](https://github.com/Yeohyundong/LunaCapture/commits/main/PRIVACY.en.md).
