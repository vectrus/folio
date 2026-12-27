function folioDecorate() {
  document.querySelectorAll('pre code.language-mermaid, pre code.mermaid').forEach(function (block) {
    var pre = block.parentElement;
    var div = document.createElement('div');
    div.className = 'mermaid';
    div.textContent = block.textContent;
    if (pre && pre.parentNode) {
      pre.parentNode.replaceChild(div, pre);
    }
  });

  if (window.mermaid) {
    window.mermaid.initialize({ startOnLoad: false, securityLevel: 'strict' });
    window.mermaid.run({ querySelector: '.mermaid' }).catch(function () {});
  }

  if (window.hljs) {
    document.querySelectorAll('pre code').forEach(function (block) {
      window.hljs.highlightElement(block);
    });
  }
}

// Called by Folio while someone types. The HTML was already cleaned.
window.folioShow = function (html) {
  var content = document.getElementById('content');
  if (!content) {
    return false;
  }

  content.innerHTML = html;
  folioDecorate();
  return true;
};

document.addEventListener('DOMContentLoaded', function () {
  folioDecorate();

  // The page has a <base>, so "#part" would otherwise leave the document.
  document.addEventListener('click', function (event) {
    var link = event.target.closest ? event.target.closest('a[href^="#"]') : null;
    if (!link) {
      return;
    }

    event.preventDefault();
    var id = decodeURIComponent(link.getAttribute('href').slice(1));
    var target = id ? document.getElementById(id) : document.body;
    if (target) {
      target.scrollIntoView();
    }
  });
});
