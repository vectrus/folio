# Style and voice

Folio can write a draft in your style and read a text aloud in your voice. Both start from things you give it yourself.

## Your writing style

Open **Research → Writing style…**, or use the button in the Blog window.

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

Open **Edit → Settings… → My voice**.

1. Confirm that it is your own voice.
2. Choose the language, and a text to read: the short standard text, one of your texts from Writing style, or any document with **Choose a blog…**. Your own blogs work best, because they have your words and your rhythm.
3. Folio shows one passage at a time. Choose **Record**, read exactly what is written in your normal tone, and choose **Stop**. A recording holds at most 20 seconds.
4. Folio says when the sound is too loud, too soft, or noisy, or when the length does not fit the text. These are rules of thumb. Play it and judge for yourself. **Record again** replaces the recording.
5. Go on with **Next not recorded**. You can stop at any time; Folio remembers where you were.

Under **Your recordings**, one recording per language is the **example**. That is the one Read aloud uses. The first good recording of 6 seconds or longer becomes the example; choose another with **Use as example**. If a language has no example, Folio uses the other language, which can be heard as an accent.

**Do more recordings make the voice better?** Not by themselves. The speech server listens only to the first 6 to 10 seconds of the example, so one clear recording counts most. More recordings give you a choice. They are also a start if you ever want to train a speech model on your voice: each one is kept with its exact text. Folio does not train a model.

### 2. Install the speech server

The voice is made by [Chatterbox TTS Server](https://github.com/devnen/Chatterbox-TTS-Server), a separate free program. It needs several gigabytes of disk space. It is quick with an NVIDIA graphics card, and slow without one.

1. Download it from its page as a ZIP file and unpack it in a folder of your own.
2. Double-click `start.bat` and choose **Portable Mode**. It downloads what it needs the first time.
3. For Dutch, open `config.yaml` and set `repo_id` under `model` to `chatterbox-multilingual`. Start it again.
4. In Folio, open **Settings → My voice** and choose **Test**. The address is normally `http://localhost:8004`.

The speech server must be running when you use your own voice.

## What happens with your voice

- The recordings are in `%AppData%\Folio\voice`, with the text you read. No session, model, or memory reads that folder. Folio sends only the example, and only to a speech server on this computer. It refuses any other address.
- Folio keeps one voice: yours. Do not record someone else.
- Before your voice reads a text, you confirm that you have read it.
- Each audio file says in its own data that the voice is made by AI. If you publish one, tell your listeners too.
- **Delete…** removes one recording, and **Delete all…** removes every recording and your consent. The speech server keeps a copy in its folder `reference_audio`; delete the files that start with `folio-my-voice` there.
