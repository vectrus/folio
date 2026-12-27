# Library and memory

## Folders and projects

**Library → Library…** shows the library folder on your disk, with the same folders and the same file names. Every folder is a project. What you add, rename, move or delete in Folio also happens in the folder, and the other way around.

- Put a Markdown file in the folder with Explorer or another program, and Folio lists it. An open Library window follows within a few seconds.
- A PDF or Word file is listed as **not read yet** until you open it. Folio then keeps the text it read in its own records, and your file stays as it is. Memory cannot search a file that is not read yet.
- Open an item, change it, and choose **Save**: Folio overwrites that file. If the file was changed elsewhere in the meantime, Folio asks first. **Save As…** makes a new file.
- Drag a document from the list to a folder on the left to move it, or right-click it and choose **Move to**. A **linked** document stays where it is. Folio asks first when a document would leave a private folder for one that more sessions or models can read.
- A file that you import from outside the library is copied into it. The original stays where it is.
- Save the same text in a second project, and that folder gets its own copy, which follows the first. Change the copy on disk, and it becomes a document of its own.
- Delete a file in Explorer, and it leaves the library too. It is then in the Windows Recycle Bin, not in Folio's trash. Put it back within 90 days and Folio recognises it.
- Folio keeps its own records in the hidden folder `.folio`, and small hidden files in each project folder. Leave those alone.
- Delete in Folio moves an item or a whole project to the trash. It is gone only when you empty the trash under **Geometric memory → Trash…**.
- When you import a newer version of the same file or page, the earlier text goes to the trash as well. The last five versions stay.
- **Who may read this project** decides what other sessions see. A new folder inside a private one starts out private as well. Memory normally looks in every project. A private project is read only by sessions that attach it. With **Only models on this computer**, Folio also refuses to send its text to an online model. Discuss and Blog post recognise such a document in a tab as well. The other sessions do not.

The library is in `%AppData%\Folio\Library`, unless you chose another folder. You can choose another folder in Settings, for example one that is backed up.

## Geometric memory

**Library → Geometric memory…** shows which texts share words, across all projects. Drag to turn the map, scroll to zoom. The lines show the likeness; the positions are only an overview.

**Dream now** looks for near-duplicates, items you marked as replaced, empty items, and web-shop text, and writes a morning report. Nothing changes until you press **Hide from memory** on a line. A hidden item stays in your library: press **Undo**, or use **More → Show hidden** later. Items that are rare, or that differ only in a number or a word such as "not", are mentioned but never offered for hiding.

A session gets only the passages that match well enough, and sometimes none. Copies of the same text count once. Searching here yourself shows weaker matches too.

Is a note out of date? Right-click it and choose **Replaced by a newer item…**. Sessions then get the newer one first, with a remark at the old one. Nothing is hidden or deleted, and **No longer replaced** undoes it. Folio also shows the dates to the models. They say when you added or changed an item, not when the text was written. For a published post they give the date of publication.

A summary, discussion, or article can get a label: **source changed** or **source removed**. The text it was made from is then no longer the same. Point at the label in the Library window to see which source it is. **Source changes unknown** means that it was saved before Folio kept track of this. Folio does not hide or rewrite the item.

It compares words, not meaning. A Dutch and an English text about the same subject connect only through words they share.

## Your published posts

Articles in **Published articles** count as your own words in every session: in Research, Discuss, Red-team, Blog post, and memory search. That is also so when a post names no sources.

- The models get the address and the date, so they can link to a post.
- The models are told that a post shows what you think and wrote before, and that it is not independent proof of a fact. To support a fact, add a source from somebody else.
- A post and its translation take one place.
- To leave a post out, right-click it in memory and choose **Hide from memory**. To leave all of them out of one session, switch memory off there.

Add them with **Import published posts from my website…** in the Library menu. See [Import and export](help:importing).

## Guidance

**Library → Guidance, rules, and moral…** holds the instructions every session receives: how to work, the standing rules, and the moral compass. You can edit them. `MORAL.md` goes with every question in full; Folio does not start a session in which it does not fit. These files steer the models but cannot guarantee what a model does.

## Back up

Copy the folder `%AppData%\Folio` to keep your library, guidance and settings safe. Saved keys only work for your Windows account on this computer.
