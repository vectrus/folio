# Folio Demo

This file exercises the Markdown features Folio is expected to render
correctly: headings, lists, task lists, tables, fenced code blocks with
syntax highlighting, links, a relative local image, and footnotes.

## Headings

### A level-3 heading

#### A level-4 heading

## Text formatting

Some *italic*, **bold**, ***bold italic***, ~~strikethrough~~, and `inline code`.

## Lists

Unordered list:

- First item
- Second item
  - Nested item A
  - Nested item B
- Third item

Ordered list:

1. Step one
2. Step two
3. Step three

## Task list

- [x] Set up the project
- [x] Render Markdown to HTML
- [ ] Ship the installer
- [ ] Take a well-earned break

## Table

| Feature          | Status | Notes                        |
| ---------------- | :----: | ----------------------------- |
| Tabs             |   ✅   | One `WebView2` per tab        |
| Live reload      |   ✅   | Debounced `FileSystemWatcher` |
| Syntax highlight |   ✅   | Vendored highlight.js         |
| Mermaid          |   ❌   | Not in scope for v1           |

## Fenced code blocks

C#:

```csharp
public static class MarkdownRenderer
{
    public static string ToHtml(string markdown) =>
        Markdig.Markdown.ToHtml(markdown, Pipeline);
}
```

Python:

```python
def greet(name: str) -> str:
    return f"Hello, {name}!"

print(greet("Folio"))
```

Bash:

```bash
for f in *.md; do
    echo "Rendering $f"
done
```

JSON:

```json
{
  "name": "Folio",
  "tabs": true,
  "liveReload": true
}
```

## Links

An inline link to [the Markdig project](https://github.com/xoofx/markdig).

A [reference-style link][Folio-repo] as well.

[Folio-repo]: https://example.com/Folio "Folio (example)"

Autolink: <https://learn.microsoft.com/microsoft-edge/webview2/>

## Local image (relative path)

This image is referenced with a path relative to this markdown file, and
should be resolved through the `Folio.local` virtual host mapping:

![Folio demo image](demo-image.png)

## Blockquote

> Live reload preserves your scroll position, within reason.
> Edit this file and watch the preview update automatically.

## Footnotes

Here is a statement with a footnote.[^1]

And here is another one.[^longnote]

[^1]: This is the first footnote.
[^longnote]: This is a longer footnote with more explanation text so you can
    see how multi-line footnote content renders.

---

*End of demo document.*
