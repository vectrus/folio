# Style and voice

Folio can write a draft in your style and read a text aloud in your voice. Both start from things you give it yourself.

## Your writing style

Open **Research → Style and voice…**, or use the button in the Blog window.

1. Choose the language. Dutch and English each have their own profile.
2. Read the profile and change it until it describes how you write. Save it.
3. Add texts that you wrote yourself, such as earlier blog posts. Three to five are enough.
4. If you like, choose **Suggest a profile**. A model compares your texts with the profile and proposes a new one. Nothing changes until you save it.

A blog draft uses the profile and parts of your newest texts. It takes over rhythm and tone, not facts. If it needs an example from your life, it asks you. The **Style** check in the Blog window compares your edited article with the same profile and texts.

The files are ordinary Markdown in `guidance\voice` inside your library folder.

## Read a text aloud

Choose **Research → Read aloud…**. Folio reads the selection, or the whole text if nothing is selected. It skips code, tables, and source lists.

You can always use a voice that Windows has. For your own voice, do the two steps below once.

### 1. Record yourself

Open **Style and voice…**, tab **My voice**. Confirm that it is your own voice, choose **Record**, and read the text on the screen. Use a quiet room and your normal tone. Folio stops after 28 seconds.

### 2. Install the speech server

The voice is made by [Chatterbox TTS Server](https://github.com/devnen/Chatterbox-TTS-Server), a separate free program. It needs several gigabytes of disk space. It is quick with an NVIDIA graphics card, and slow without one.

1. Download it from its page as a ZIP file and unpack it in a folder of your own.
2. Double-click `start.bat` and choose **Portable Mode**. It downloads what it needs the first time.
3. For Dutch, open `config.yaml` and set `repo_id` under `model` to `chatterbox-multilingual`. Start it again.
4. In Folio, choose **Test** in the tab **My voice**. The address is normally `http://localhost:8004`.

The speech server must be running when you use your own voice.

## What happens with your voice

- The recording is in `%AppData%\Folio\voice`. Folio sends it only to a speech server on this computer and refuses any other address.
- Folio keeps one voice: yours. Do not record someone else.
- Before your voice reads a text, you confirm that you have read it.
- Each audio file says in its own data that the voice is made by AI. If you publish one, tell your listeners too.
- **Delete recording…** removes it from Folio. The speech server keeps a copy in its folder `reference_audio`; delete the files that start with `folio-my-voice` there.
