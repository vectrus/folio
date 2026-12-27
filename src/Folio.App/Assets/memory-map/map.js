import * as THREE from "./three.module.min.js";

const canvas = document.getElementById("map");
const hoverEl = document.getElementById("hover");
const legendEl = document.getElementById("legend");
const edgeEl = document.getElementById("edgeInfo");
const fpsEl = document.getElementById("fps");
const menuEl = document.getElementById("menu");
const labelsEl = document.getElementById("labels");
const linesPanel = document.getElementById("linesPanel");

const PALETTE = [0x0f766e, 0x2b6cb0, 0xb45309, 0xbe3a63, 0x5b3a8c, 0x4d7c0f];
const OTHER = 0x5c6675;

const state = {
  graph: { nodes: [], edges: [], highlightIds: [], selectedNodeId: null, selectedEdgeKey: null },
  mode3d: true,
  colorMode: "project",
  minScore: 0.08,
  kinds: { Similar: true, DerivedFrom: true, Linked: true },
  dirty: true,
  frames: 0,
  lastFps: performance.now(),
};

const renderer = new THREE.WebGLRenderer({ canvas, antialias: true, alpha: false });
renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2));
const scene = new THREE.Scene();
scene.background = new THREE.Color(0xf4f7fa);
const camera = new THREE.PerspectiveCamera(50, 1, 0.01, 100);
scene.add(new THREE.AmbientLight(0xffffff, 0.95));

let pointMeshes = [];
let glowMeshes = [];
let lines = null;
let selectedLines = null;
let nodeIndex = new Map();
let groupColors = new Map();
const raycaster = new THREE.Raycaster();
const pointer = new THREE.Vector2();
const spherical = { theta: 0.7, phi: 1.1, radius: 3.2 };
const target = new THREE.Vector3();
let dragging = null;
let lastX = 0;
let lastY = 0;
let startX = 0;
let startY = 0;
let downButton = 0;
let fittedLayout = "";
let menuNodeId = null;
let hoverNodeId = null;

function post(message) {
  if (window.chrome && window.chrome.webview) {
    window.chrome.webview.postMessage(message);
  }
}

function groupKey(node) {
  return state.colorMode === "cluster" ? (node.clusterId || node.projectId || "") : (node.projectId || "");
}

function groupName(node) {
  return state.colorMode === "cluster" ? (node.clusterLabel || "Theme") : (node.projectName || "Project");
}

function assignColors(nodes) {
  const counts = new Map();
  const names = new Map();
  for (const node of nodes) {
    const key = groupKey(node);
    counts.set(key, (counts.get(key) || 0) + 1);
    names.set(key, groupName(node));
  }
  const ranked = [...counts.entries()].sort((a, b) => b[1] - a[1] || String(names.get(a[0])).localeCompare(String(names.get(b[0]))));
  groupColors = new Map();
  ranked.forEach(([key], index) => {
    groupColors.set(key, index < PALETTE.length ? PALETTE[index] : OTHER);
  });
}

function colorFor(node) {
  return new THREE.Color(groupColors.get(groupKey(node)) ?? OTHER);
}

function madeInFolio(kind) {
  return kind === "Research" || kind === "RedTeam" || kind === "Summarize" || kind === "Discuss" || kind === "Blog";
}

function geometryForKind(kind) {
  if (madeInFolio(kind)) return new THREE.OctahedronGeometry(0.034, 0);
  if (kind === "Note") return new THREE.BoxGeometry(0.044, 0.044, 0.044);
  return new THREE.SphereGeometry(0.028, 12, 12);
}

function resize() {
  const width = canvas.clientWidth || window.innerWidth;
  const height = canvas.clientHeight || window.innerHeight;
  renderer.setSize(width, height, false);
  camera.aspect = width / Math.max(1, height);
  camera.updateProjectionMatrix();
  state.dirty = true;
}

function applyCamera() {
  if (!state.mode3d) {
    camera.up.set(0, 1, 0);
    camera.position.set(target.x, target.y, target.z + spherical.radius);
    camera.lookAt(target);
    camera.updateMatrixWorld();
    return;
  }
  const sinPhi = Math.sin(spherical.phi);
  camera.up.set(0, 1, 0);
  camera.position.set(
    target.x + spherical.radius * sinPhi * Math.sin(spherical.theta),
    target.y + spherical.radius * Math.cos(spherical.phi),
    target.z + spherical.radius * sinPhi * Math.cos(spherical.theta)
  );
  camera.lookAt(target);
  camera.updateMatrixWorld();
}

function edgeKind(edge) {
  const kind = String(edge.kind || "");
  if (/^similar$/i.test(kind)) return "Similar";
  if (/^derivedfrom$/i.test(kind)) return "DerivedFrom";
  if (/^linked$/i.test(kind)) return "Linked";
  return kind;
}

function visibleEdges() {
  return (state.graph.edges || []).filter((edge) => {
    const kind = edgeKind(edge);
    if (state.kinds[kind] === false) return false;
    if (kind === "Similar" && edge.score < state.minScore) return false;
    return nodeIndex.has(edge.fromId) && nodeIndex.has(edge.toId);
  });
}

function disposeMeshes() {
  for (const mesh of pointMeshes.concat(glowMeshes)) {
    scene.remove(mesh);
    mesh.geometry.dispose();
    mesh.material.dispose();
  }
  pointMeshes = [];
  glowMeshes = [];
  if (lines) {
    scene.remove(lines);
    lines.geometry.dispose();
    lines.material.dispose();
    lines = null;
  }
  if (selectedLines) {
    scene.remove(selectedLines);
    selectedLines.geometry.dispose();
    selectedLines.material.dispose();
    selectedLines = null;
  }
}

function rebuild() {
  disposeMeshes();
  const nodes = state.graph.nodes || [];
  nodeIndex = new Map(nodes.map((node, i) => [node.id, i]));
  assignColors(nodes);

  const groups = new Map();
  for (const node of nodes) {
    const kind = node.kind || "Source";
    const bucket = madeInFolio(kind) ? "Made" : kind === "Note" ? "Note" : "Source";
    if (!groups.has(bucket)) groups.set(bucket, []);
    groups.get(bucket).push(node);
  }

  const selected = state.graph.selectedNodeId;
  const selectedEdge = (state.graph.edges || []).find((edge) => edge.key === state.graph.selectedEdgeKey);
  const highlights = new Set(state.graph.highlightIds || []);
  const dummy = new THREE.Object3D();
  for (const [kind, group] of groups) {
    const geometry = geometryForKind(kind === "Made" ? "Research" : kind);
    const material = new THREE.MeshBasicMaterial();
    const mesh = new THREE.InstancedMesh(geometry, material, Math.max(1, group.length));
    mesh.count = group.length;
    mesh.frustumCulled = false;
    mesh.userData.nodes = group;
    group.forEach((node, i) => {
      dummy.position.set(node.x, node.y, state.mode3d ? node.z : 0);
      const selectedNode = selected && node.id === selected;
      const onSelectedEdge = selectedEdge && (selectedEdge.fromId === node.id || selectedEdge.toId === node.id);
      const fade = selected && !selectedNode && !connected(selected, node.id) && !onSelectedEdge ? 0.2 : 1;
      dummy.scale.setScalar(selectedNode || onSelectedEdge ? 1.2 : 1);
      dummy.updateMatrix();
      mesh.setMatrixAt(i, dummy.matrix);
      const color = colorFor(node);
      if ((highlights.size > 0 && !highlights.has(node.id)) || fade < 1) {
        color.multiplyScalar(fade < 1 ? 0.35 : 0.45);
      }
      mesh.setColorAt(i, color);
    });
    mesh.instanceMatrix.needsUpdate = true;
    if (mesh.instanceColor) mesh.instanceColor.needsUpdate = true;
    mesh.computeBoundingSphere();
    scene.add(mesh);
    pointMeshes.push(mesh);
  }

  if (nodes.length <= 500) {
    const glowGeometry = new THREE.SphereGeometry(0.07, 8, 8);
    const glowMaterial = new THREE.MeshBasicMaterial({ transparent: true, opacity: 0.16, depthWrite: false });
    const glow = new THREE.InstancedMesh(glowGeometry, glowMaterial, Math.max(1, nodes.length));
    glow.count = nodes.length;
    glow.frustumCulled = false;
    nodes.forEach((node, i) => {
      dummy.position.set(node.x, node.y, state.mode3d ? node.z : 0);
      dummy.scale.setScalar(1);
      dummy.updateMatrix();
      glow.setMatrixAt(i, dummy.matrix);
      glow.setColorAt(i, colorFor(node));
    });
    glow.instanceMatrix.needsUpdate = true;
    if (glow.instanceColor) glow.instanceColor.needsUpdate = true;
    scene.add(glow);
    glowMeshes.push(glow);
  }

  const edges = visibleEdges();
  const positions = new Float32Array(Math.max(1, edges.length) * 6);
  edges.forEach((edge, i) => {
    const a = nodes[nodeIndex.get(edge.fromId)];
    const b = nodes[nodeIndex.get(edge.toId)];
    positions[i * 6] = a.x;
    positions[i * 6 + 1] = a.y;
    positions[i * 6 + 2] = state.mode3d ? a.z : 0;
    positions[i * 6 + 3] = b.x;
    positions[i * 6 + 4] = b.y;
    positions[i * 6 + 5] = state.mode3d ? b.z : 0;
  });
  const lineGeometry = new THREE.BufferGeometry();
  lineGeometry.setAttribute("position", new THREE.BufferAttribute(positions, 3));
  lines = new THREE.LineSegments(lineGeometry, new THREE.LineBasicMaterial({ color: 0x8b95a3, transparent: true, opacity: 0.7 }));
  lines.frustumCulled = false;
  scene.add(lines);

  if (selectedEdge && nodeIndex.has(selectedEdge.fromId) && nodeIndex.has(selectedEdge.toId)) {
    const a = nodes[nodeIndex.get(selectedEdge.fromId)];
    const b = nodes[nodeIndex.get(selectedEdge.toId)];
    const selectedGeometry = new THREE.BufferGeometry();
    selectedGeometry.setAttribute("position", new THREE.BufferAttribute(new Float32Array([
      a.x, a.y, state.mode3d ? a.z : 0,
      b.x, b.y, state.mode3d ? b.z : 0,
    ]), 3));
    selectedLines = new THREE.LineSegments(selectedGeometry, new THREE.LineBasicMaterial({ color: 0x0f766e }));
    scene.add(selectedLines);
  }

  updateLegend(nodes);
  updateLabels();
  state.dirty = true;
}

function connected(fromId, toId) {
  return (state.graph.edges || []).some((edge) =>
    (edge.fromId === fromId && edge.toId === toId) || (edge.fromId === toId && edge.toId === fromId));
}

function updateLegend(nodes) {
  legendEl.replaceChildren();
  if (nodes.length === 0) {
    legendEl.textContent = "Waiting for memory nodes…";
    return;
  }
  const groups = new Map();
  for (const node of nodes) {
    const key = groupKey(node);
    if (!groups.has(key)) groups.set(key, { name: groupName(node), count: 0, color: groupColors.get(key) ?? OTHER });
    groups.get(key).count += 1;
  }
  for (const group of groups.values()) {
    const row = document.createElement("div");
    row.className = "row";
    const swatch = document.createElement("span");
    swatch.className = "swatch";
    swatch.style.background = `#${group.color.toString(16).padStart(6, "0")}`;
    const text = document.createElement("span");
    text.textContent = `${group.name} (${group.count})`;
    row.appendChild(swatch);
    row.appendChild(text);
    legendEl.appendChild(row);
  }
  const shapes = document.createElement("div");
  shapes.textContent = "Source · Note · Made in Folio";
  legendEl.appendChild(shapes);
}

function project(node) {
  const vector = new THREE.Vector3(node.x, node.y, state.mode3d ? node.z : 0).project(camera);
  const width = canvas.clientWidth || window.innerWidth;
  const height = canvas.clientHeight || window.innerHeight;
  return {
    x: (vector.x * 0.5 + 0.5) * width,
    y: (-vector.y * 0.5 + 0.5) * height,
  };
}

function updateLabels() {
  labelsEl.replaceChildren();
  const nodes = state.graph.nodes || [];
  if (nodes.length === 0) return;
  const selected = nodes.find((node) => node.id === state.graph.selectedNodeId);
  const chosen = [];
  if (selected) chosen.push(selected);
  if (selected) {
    for (const node of nodes) {
      if (chosen.length >= 14) break;
      if (node.id !== selected.id && connected(selected.id, node.id)) chosen.push(node);
    }
  }
  const hovered = nodes.find((node) => node.id === hoverNodeId);
  if (hovered && !chosen.includes(hovered) && chosen.length < 14) chosen.push(hovered);
  const used = [];
  for (const node of chosen) {
    const point = project(node);
    if (used.some((other) => Math.abs(other.x - point.x) < 80 && Math.abs(other.y - point.y) < 18)) continue;
    used.push(point);
    const label = document.createElement("span");
    label.textContent = node.title || "";
    label.style.left = `${point.x}px`;
    label.style.top = `${point.y}px`;
    labelsEl.appendChild(label);
  }
}

function fitView() {
  const nodes = state.graph.nodes || [];
  if (nodes.length === 0) {
    target.set(0, 0, 0);
    spherical.radius = 3.2;
    state.dirty = true;
    return;
  }
  let minX = Infinity, minY = Infinity, minZ = Infinity;
  let maxX = -Infinity, maxY = -Infinity, maxZ = -Infinity;
  for (const node of nodes) {
    const z = state.mode3d ? node.z : 0;
    minX = Math.min(minX, node.x);
    minY = Math.min(minY, node.y);
    minZ = Math.min(minZ, z);
    maxX = Math.max(maxX, node.x);
    maxY = Math.max(maxY, node.y);
    maxZ = Math.max(maxZ, z);
  }
  target.set((minX + maxX) / 2, (minY + maxY) / 2, (minZ + maxZ) / 2);
  const span = Math.max(maxX - minX, maxY - minY, maxZ - minZ, 0.45);
  spherical.theta = 0.7;
  spherical.phi = 1.1;
  spherical.radius = Math.min(12, Math.max(1.4, span * 2.1));
  state.dirty = true;
}

function hideMenu() {
  menuEl.hidden = true;
  menuNodeId = null;
}

function showMenu(event, nodeId) {
  menuNodeId = nodeId;
  menuEl.hidden = false;
  menuEl.style.left = `${event.clientX}px`;
  menuEl.style.top = `${event.clientY}px`;
}

function pick(event) {
  const rect = canvas.getBoundingClientRect();
  pointer.x = ((event.clientX - rect.left) / rect.width) * 2 - 1;
  pointer.y = -((event.clientY - rect.top) / rect.height) * 2 + 1;
  applyCamera();
  raycaster.setFromCamera(pointer, camera);
  let best = null;
  for (const mesh of pointMeshes) {
    mesh.updateMatrixWorld();
    const hits = raycaster.intersectObject(mesh, false);
    for (const hit of hits) {
      if (hit.instanceId == null) continue;
      if (!best || hit.distance < best.distance) {
        best = { distance: hit.distance, node: mesh.userData.nodes[hit.instanceId] };
      }
    }
  }
  if (best && best.node) return { node: best.node };
  if (lines) {
    raycaster.params.Line.threshold = 0.04;
    const hits = raycaster.intersectObject(lines);
    if (hits.length > 0) {
      const edgeIndex = Math.floor((hits[0].index ?? 0) / 2);
      return { edge: visibleEdges()[edgeIndex] };
    }
  }
  return {};
}

function showHover(hit) {
  hoverEl.replaceChildren();
  edgeEl.replaceChildren();
  hoverNodeId = hit.node ? hit.node.id : null;
  if (hit.node) {
    hoverEl.textContent = `${hit.node.title} · ${hit.node.projectName} · ${hit.node.kind}`;
  } else if (hit.edge) {
    const from = state.graph.nodes.find((n) => n.id === hit.edge.fromId);
    const to = state.graph.nodes.find((n) => n.id === hit.edge.toId);
    const terms = (hit.edge.sharedTerms || []).join(", ");
    edgeEl.textContent = `${edgeKind(hit.edge)} ${hit.edge.score.toFixed(3)}\n${from ? from.title : "?"} — ${to ? to.title : "?"}\n${terms}`;
  }
  updateLabels();
}

function render() {
  applyCamera();
  renderer.render(scene, camera);
  updateLabels();
  state.frames += 1;
  const now = performance.now();
  const interval = dragging ? 250 : 1000;
  if (now - state.lastFps >= interval) {
    const fps = state.frames * 1000 / (now - state.lastFps);
    if (state.frames > 1) {
      fpsEl.textContent = `${fps.toFixed(0)} fps`;
      post({ type: "fps", fps });
    } else if (!/\d/.test(fpsEl.textContent || "")) {
      fpsEl.textContent = "idle";
    }
    state.frames = 0;
    state.lastFps = now;
  }
}

function loop() {
  if (state.dirty || dragging) {
    render();
    state.dirty = false;
  }
  requestAnimationFrame(loop);
}

function layoutKey(nodes) {
  return (nodes || []).map((node) => `${node.id}:${Number(node.x).toFixed(3)},${Number(node.y).toFixed(3)},${Number(node.z).toFixed(3)}`).join("|");
}

function updateHighlightChip() {
  const button = document.getElementById("clearHighlight");
  if (!button) return;
  const nodes = state.graph.nodes || [];
  const highlights = state.graph.highlightIds || [];
  if (highlights.length > 0 && highlights.length < nodes.length) {
    button.hidden = false;
    button.textContent = "Showing " + highlights.length + " of " + nodes.length;
  } else {
    button.hidden = true;
  }
}

function setGraph(graph) {
  state.graph = graph || state.graph;
  const key = layoutKey(state.graph.nodes);
  const shouldFit = key !== fittedLayout;
  fittedLayout = key;
  rebuild();
  updateHighlightChip();
  if (shouldFit) fitView();
}

function setMode(mode3d) {
  state.mode3d = mode3d;
  document.getElementById("toggleDim").classList.toggle("on", mode3d);
  document.getElementById("mode2d").classList.toggle("on", !mode3d);
  rebuild();
  fitView();
}

function setColor(mode) {
  state.colorMode = mode;
  document.getElementById("colorModeProject").classList.toggle("on", mode === "project");
  document.getElementById("colorMode").classList.toggle("on", mode === "cluster");
  rebuild();
}

window.folioMemoryMap = {
  setGraph,
  setColor,
  resetView() { fitView(); },
};

document.getElementById("resetView").onclick = () => window.folioMemoryMap.resetView();
document.getElementById("clearHighlight").onclick = () => post({ type: "clearHighlight" });
document.getElementById("toggleDim").onclick = () => setMode(true);
document.getElementById("mode2d").onclick = () => setMode(false);
document.getElementById("colorModeProject").onclick = () => setColor("project");
document.getElementById("colorMode").onclick = () => setColor("cluster");
document.getElementById("linesMenu").onclick = () => { linesPanel.hidden = !linesPanel.hidden; };
document.getElementById("strength").oninput = (event) => {
  state.minScore = Number(event.target.value) / 100;
  rebuild();
};
document.getElementById("edgeSimilar").onchange = (event) => {
  state.kinds.Similar = event.target.checked;
  rebuild();
};
document.getElementById("edgeDerived").onchange = (event) => {
  state.kinds.DerivedFrom = event.target.checked;
  rebuild();
};
document.getElementById("edgeLinked").onchange = (event) => {
  state.kinds.Linked = event.target.checked;
  rebuild();
};

for (const button of menuEl.querySelectorAll("button")) {
  button.addEventListener("click", (event) => {
    event.stopPropagation();
    if (menuNodeId) post({ type: button.dataset.action, nodeId: menuNodeId });
    hideMenu();
  });
}

canvas.addEventListener("pointerdown", (event) => {
  hideMenu();
  dragging = event.button === 2 ? "pan" : "rotate";
  downButton = event.button;
  startX = event.clientX;
  startY = event.clientY;
  lastX = event.clientX;
  lastY = event.clientY;
  canvas.setPointerCapture(event.pointerId);
});
canvas.addEventListener("pointerup", (event) => {
  const moved = Math.abs(event.clientX - startX) + Math.abs(event.clientY - startY);
  dragging = null;
  if (moved >= 12) return;
  const hit = pick(event);
  if (downButton === 2) {
    if (hit.node) {
      post({ type: "selectNode", nodeId: hit.node.id });
      showMenu(event, hit.node.id);
    }
    return;
  }
  if (hit.node) post({ type: "selectNode", nodeId: hit.node.id });
  else if (hit.edge) post({ type: "selectEdge", edgeKey: hit.edge.key });
});
canvas.addEventListener("pointermove", (event) => {
  if (dragging) {
    const dx = event.clientX - lastX;
    const dy = event.clientY - lastY;
    lastX = event.clientX;
    lastY = event.clientY;
    if (dragging === "rotate" && state.mode3d) {
      spherical.theta -= dx * 0.01;
      spherical.phi = Math.min(3.0, Math.max(0.15, spherical.phi - dy * 0.01));
    } else {
      const right = new THREE.Vector3();
      const up = new THREE.Vector3();
      camera.matrixWorld.extractBasis(right, up, new THREE.Vector3());
      target.addScaledVector(right, -dx * 0.003 * spherical.radius);
      target.addScaledVector(up, dy * 0.003 * spherical.radius);
    }
    state.dirty = true;
    return;
  }
  showHover(pick(event));
});
canvas.addEventListener("dblclick", (event) => {
  const hit = pick(event);
  if (hit.node) post({ type: "openNode", nodeId: hit.node.id });
});
canvas.addEventListener("wheel", (event) => {
  event.preventDefault();
  spherical.radius = Math.min(12, Math.max(0.6, spherical.radius + event.deltaY * 0.002));
  state.dirty = true;
}, { passive: false });
canvas.addEventListener("contextmenu", (event) => event.preventDefault());
window.addEventListener("resize", resize);
window.addEventListener("keydown", (event) => {
  if (event.key === "Escape") hideMenu();
});

function receiveGraph(payload) {
  let data = payload;
  if (typeof data === "string") data = JSON.parse(data);
  if (data && data.nodes) setGraph(data);
}

if (window.chrome && window.chrome.webview) {
  window.chrome.webview.addEventListener("message", (event) => receiveGraph(event.data));
}
window.addEventListener("message", (event) => receiveGraph(event.data));

window.addEventListener("error", (event) => {
  post({ type: "fallback", reason: event.message || "The 3D map script failed." });
});

try {
  const probe = document.createElement("canvas").getContext("webgl");
  if (!probe) post({ type: "fallback", reason: "WebGL is unavailable." });
} catch (error) {
  post({ type: "fallback", reason: "WebGL is unavailable." });
}

if (window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches) {
  state.dirty = true;
}

setMode(true);
setColor("project");
resize();
loop();
post({ type: "ready" });
