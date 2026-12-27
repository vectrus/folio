import * as THREE from "./three.module.min.js";

const canvas = document.getElementById("map");
const hoverEl = document.getElementById("hover");
const legendEl = document.getElementById("legend");
const edgeEl = document.getElementById("edgeInfo");
const fpsEl = document.getElementById("fps");
const menuEl = document.getElementById("menu");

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
scene.background = new THREE.Color(0x11151c);
const camera = new THREE.PerspectiveCamera(50, 1, 0.01, 100);
scene.add(new THREE.AmbientLight(0xffffff, 0.85));

let pointMeshes = [];
let lines = null;
let nodeIndex = new Map();
const raycaster = new THREE.Raycaster();
const pointer = new THREE.Vector2();
const spherical = { theta: 0.7, phi: 1.1, radius: 3.2 };
const target = new THREE.Vector3();
let dragging = null;
let lastX = 0;
let lastY = 0;
let downButton = 0;
let fittedLayout = "";
let menuNodeId = null;

function post(message) {
  if (window.chrome && window.chrome.webview) {
    window.chrome.webview.postMessage(message);
  }
}

function hashColor(text) {
  let hash = 0;
  for (const ch of text || "") {
    hash = (hash * 33) + ch.charCodeAt(0);
  }
  const r = 60 + (Math.abs(hash) % 140);
  const g = 80 + (Math.abs((hash / 7) | 0) % 120);
  const b = 90 + (Math.abs((hash / 13) | 0) % 110);
  return new THREE.Color(r / 255, g / 255, b / 255);
}

function kindScale(kind) {
  if (kind === "Research") return 1.25;
  if (kind === "Note") return 0.9;
  return 1.05;
}

function geometryForKind(kind) {
  if (kind === "Research") return new THREE.OctahedronGeometry(0.034, 0);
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
    spherical.phi = 0.08;
  }
  const sinPhi = Math.sin(spherical.phi);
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
    if (!state.kinds[kind]) return false;
    if (kind === "Similar" && edge.score < state.minScore) return false;
    return nodeIndex.has(edge.fromId) && nodeIndex.has(edge.toId);
  });
}

function disposeMeshes() {
  for (const mesh of pointMeshes) {
    scene.remove(mesh);
    mesh.geometry.dispose();
    mesh.material.dispose();
  }
  pointMeshes = [];
  if (lines) {
    scene.remove(lines);
    lines.geometry.dispose();
    lines.material.dispose();
    lines = null;
  }
}

function rebuild() {
  disposeMeshes();

  const nodes = state.graph.nodes || [];
  nodeIndex = new Map(nodes.map((node, i) => [node.id, i]));
  const groups = new Map();
  for (const node of nodes) {
    const kind = node.kind || "Source";
    if (!groups.has(kind)) groups.set(kind, []);
    groups.get(kind).push(node);
  }

  const selected = state.graph.selectedNodeId;
  const highlights = new Set(state.graph.highlightIds || []);
  const dummy = new THREE.Object3D();
  for (const [kind, group] of groups) {
    const geometry = geometryForKind(kind);
    const material = new THREE.MeshBasicMaterial();
    const mesh = new THREE.InstancedMesh(geometry, material, Math.max(1, group.length));
    mesh.count = group.length;
    mesh.frustumCulled = false;
    mesh.userData.nodes = group;
    group.forEach((node, i) => {
      dummy.position.set(node.x, node.y, state.mode3d ? node.z : 0);
      const selectedNode = selected && node.id === selected;
      const fade = selected && !selectedNode && !connected(selected, node.id) ? 0.35 : 1;
      dummy.scale.setScalar(kindScale(node.kind) * (selectedNode ? 1.45 : 1) * fade);
      dummy.updateMatrix();
      mesh.setMatrixAt(i, dummy.matrix);
      const color = hashColor(state.colorMode === "cluster" ? (node.clusterId || node.projectId) : node.projectId);
      if (highlights.size > 0 && !highlights.has(node.id)) {
        color.multiplyScalar(0.35);
      }
      mesh.setColorAt(i, color);
    });
    mesh.instanceMatrix.needsUpdate = true;
    if (mesh.instanceColor) mesh.instanceColor.needsUpdate = true;
    mesh.computeBoundingSphere();
    scene.add(mesh);
    pointMeshes.push(mesh);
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
  const lineMaterial = new THREE.LineBasicMaterial({ color: 0xf2f6ff, transparent: true, opacity: 1 });
  lines = new THREE.LineSegments(lineGeometry, lineMaterial);
  lines.frustumCulled = false;
  scene.add(lines);
  updateLegend(nodes);
  state.dirty = true;
}

function connected(fromId, toId) {
  return (state.graph.edges || []).some((edge) =>
    (edge.fromId === fromId && edge.toId === toId) || (edge.fromId === toId && edge.toId === fromId));
}

function updateLegend(nodes) {
  const groups = new Map();
  for (const node of nodes) {
    const key = state.colorMode === "cluster" ? (node.clusterLabel || "cluster") : (node.projectName || "project");
    groups.set(key, (groups.get(key) || 0) + 1);
  }
  legendEl.replaceChildren();
  if (nodes.length === 0) {
    legendEl.textContent = "Waiting for memory nodes…";
    return;
  }
  for (const [label, count] of groups) {
    const row = document.createElement("div");
    row.textContent = `${label} (${count})`;
    legendEl.appendChild(row);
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
  let minX = Infinity;
  let minY = Infinity;
  let minZ = Infinity;
  let maxX = -Infinity;
  let maxY = -Infinity;
  let maxZ = -Infinity;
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
  spherical.phi = state.mode3d ? 1.1 : 0.08;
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
  for (const mesh of pointMeshes) {
    mesh.updateMatrixWorld();
    const hits = raycaster.intersectObject(mesh, false);
    if (hits.length > 0 && hits[0].instanceId != null) {
      const node = mesh.userData.nodes[hits[0].instanceId];
      if (node) return { node };
    }
  }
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
  if (hit.node) {
    hoverEl.textContent = `${hit.node.title} · ${hit.node.projectName} · ${hit.node.kind}`;
  } else if (hit.edge) {
    const from = state.graph.nodes.find((n) => n.id === hit.edge.fromId);
    const to = state.graph.nodes.find((n) => n.id === hit.edge.toId);
    const terms = (hit.edge.sharedTerms || []).join(", ");
    edgeEl.textContent = `${edgeKind(hit.edge)} ${hit.edge.score.toFixed(3)}\n${from ? from.title : "?"} — ${to ? to.title : "?"}\n${terms}`;
  }
}

function render() {
  applyCamera();
  renderer.render(scene, camera);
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

function setGraph(graph) {
  state.graph = graph || state.graph;
  const key = layoutKey(state.graph.nodes);
  const shouldFit = key !== fittedLayout;
  fittedLayout = key;
  rebuild();
  if (shouldFit) {
    fitView();
  }
}

window.folioMemoryMap = {
  setGraph,
  resetView() {
    fitView();
  },
};

document.getElementById("resetView").onclick = () => window.folioMemoryMap.resetView();
document.getElementById("toggleDim").onclick = () => {
  state.mode3d = !state.mode3d;
  rebuild();
  fitView();
};
document.getElementById("colorMode").onchange = (event) => {
  state.colorMode = event.target.value;
  rebuild();
};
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
    if (menuNodeId) {
      post({ type: button.dataset.action, nodeId: menuNodeId });
    }
    hideMenu();
  });
}

canvas.addEventListener("pointerdown", (event) => {
  hideMenu();
  dragging = event.button === 2 ? "pan" : "rotate";
  downButton = event.button;
  lastX = event.clientX;
  lastY = event.clientY;
  canvas.setPointerCapture(event.pointerId);
});
canvas.addEventListener("pointerup", (event) => {
  const moved = Math.abs(event.clientX - lastX) + Math.abs(event.clientY - lastY);
  dragging = null;
  if (moved >= 12) {
    return;
  }
  const hit = pick(event);
  if (downButton === 2) {
    if (hit.node) {
      post({ type: "selectNode", nodeId: hit.node.id });
      showMenu(event, hit.node.id);
    }
    return;
  }
  if (hit.node) {
    post({ type: "selectNode", nodeId: hit.node.id });
  } else if (hit.edge) {
    post({ type: "selectEdge", edgeKey: hit.edge.key });
  }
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
      target.x -= dx * 0.003 * spherical.radius;
      target.y += dy * 0.003 * spherical.radius;
    }
    state.dirty = true;
    return;
  }
  showHover(pick(event));
});
canvas.addEventListener("dblclick", (event) => {
  const hit = pick(event);
  if (hit.node) {
    post({ type: "openNode", nodeId: hit.node.id });
  }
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
  if (typeof data === "string") {
    data = JSON.parse(data);
  }
  if (data && data.nodes) {
    setGraph(data);
  }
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
  if (!probe) {
    post({ type: "fallback", reason: "WebGL is unavailable." });
  }
} catch (error) {
  post({ type: "fallback", reason: "WebGL is unavailable." });
}

if (window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches) {
  state.dirty = true;
}

resize();
loop();
post({ type: "ready" });
