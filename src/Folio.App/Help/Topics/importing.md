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
