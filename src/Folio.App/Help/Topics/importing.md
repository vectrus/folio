# Import and export

## What you can import

| Source | What happens |
|---|---|
| Word (`.docx`) | Becomes an editable document. Better with Pandoc installed. |
| PDF with text | Folio reads the text and rebuilds paragraphs, headings and lists. Nothing extra needed. |
| Scanned PDF | Needs text recognition. See [Scanned PDFs](help:ocr). |
| Web page | The main text of a public page. Pages behind a login do not work. |
| YouTube | The transcript, when the video has one. |

Use **File → Import**, or **Open a document** and **Import from the web** on the start screen.

## Posts from your own website

**Library → Import published posts from my website…** is for texts that you wrote yourself.

1. Enter the address of your website and press **Find posts**. Folio reads the list of pages that the site publishes for search engines, and its feed. A page counts as a post when it states its date of publication.
2. Look at the list. Clear a check mark to leave a post out. Each language version is a post of its own.
3. Press **Add to library**. The posts go to **Published articles**, with their address and date.

Import again later to add only the new posts. Folio does not change or remove a post that is already in your library. If a page could not be read, the window names it and says why; try again, or use **File → Import from URL** for that page.

[What sessions do with your posts](help:library)

## What to expect from a PDF

A PDF stores letters at positions on a page, not sentences. Folio works out the words, lines and paragraphs from those positions. It leaves out page numbers and titles that repeat on every page.

- Tables become plain lines of text.
- Pictures are not imported from PDFs with text.
- A heading is recognised by its larger letters. A heading in the same size as the text stays a normal line.

Compare important passages with the original.

## Combine

**Tools → Combine documents…** joins several documents into one, in the order you choose.

## Export

**Tools → Convert / Export…** makes Word, PDF, HTML, EPUB and other files. It needs Pandoc. For PDF, Folio uses MiKTeX when it is installed, and otherwise prints through Microsoft Edge.

The [Setup check](help:setup) shows whether Pandoc and MiKTeX are installed.
