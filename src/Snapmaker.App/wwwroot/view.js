// 3D-Ansicht des Snapmaker 2.0 A350T. Maße in Millimetern, vereinfacht.
// Maschinenachsen: X = Kopf auf dem Querträger, Y = Bett, Z = Querträger an den Türmen.
// Szene: x nach rechts, y nach oben, z zum Betrachter (Vorderseite der Maschine).
import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';

const BED_TOP = 70;       // Höhe der Bettoberfläche über dem Tisch
const TIP_Z = 30;         // Ebene, in der die Werkzeugspitze liegt
const TOWER_X = 245;      // Abstand der Z-Türme von der Mitte
const TOWER_HEIGHT = 580;

export function createView(canvas) {
  const renderer = new THREE.WebGLRenderer({ canvas, antialias: true, alpha: true });
  renderer.setPixelRatio(Math.min(window.devicePixelRatio, 2));
  renderer.shadowMap.enabled = true;

  const scene = new THREE.Scene();
  const camera = new THREE.PerspectiveCamera(40, 1, 10, 6000);
  camera.position.set(700, 640, 1050);

  const controls = new OrbitControls(camera, canvas);
  controls.target.set(0, 270, 0);
  controls.enableDamping = true;
  controls.maxPolarAngle = Math.PI / 2 - 0.02;
  controls.minDistance = 300;
  controls.maxDistance = 2500;

  scene.add(new THREE.HemisphereLight(0xffffff, 0x555a66, 1.5));
  const sun = new THREE.DirectionalLight(0xffffff, 2);
  sun.position.set(400, 900, 600);
  sun.castShadow = true;
  sun.shadow.mapSize.set(2048, 2048);
  Object.assign(sun.shadow.camera, { left: -700, right: 700, top: 700, bottom: -700, near: 100, far: 2500 });
  scene.add(sun);

  const metal = new THREE.MeshStandardMaterial({ color: 0x596170, metalness: 0.15, roughness: 0.55 });
  const metalLight = new THREE.MeshStandardMaterial({ color: 0x7d8696, metalness: 0.15, roughness: 0.5 });
  const bedMaterial = new THREE.MeshStandardMaterial({ color: 0x2f333b, metalness: 0.05, roughness: 0.85 });
  const headMaterial = new THREE.MeshStandardMaterial({ color: 0x454c5a, metalness: 0.15, roughness: 0.5 });
  const headUnhomed = new THREE.MeshStandardMaterial({ color: 0xb4bac4, metalness: 0.05, roughness: 0.8 });
  const tipMaterial = new THREE.MeshStandardMaterial({ color: 0xff8a1f, emissive: 0x7a3300 });

  const box = (w, h, d, material, x, y, z, parent = scene) => {
    const mesh = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), material);
    mesh.position.set(x, y, z);
    mesh.castShadow = true;
    mesh.receiveShadow = true;
    parent.add(mesh);
    return mesh;
  };

  // Tisch
  const floor = new THREE.Mesh(
    new THREE.PlaneGeometry(3000, 3000),
    new THREE.ShadowMaterial({ opacity: 0.18 }));
  floor.rotation.x = -Math.PI / 2;
  floor.receiveShadow = true;
  scene.add(floor);
  const grid = new THREE.GridHelper(1600, 32, 0x8892a0, 0x8892a0);
  grid.material.transparent = true;
  grid.material.opacity = 0.25;
  scene.add(grid);

  // Feststehender Rahmen: zwei Y-Module unter dem Bett, Querstreben, zwei Z-Türme.
  box(56, 46, 560, metal, -110, 23, 0);
  box(56, 46, 560, metal, 110, 23, 0);
  box(2 * TOWER_X + 56, 24, 70, metalLight, 0, 12, -20);
  box(56, TOWER_HEIGHT, 46, metal, -TOWER_X, TOWER_HEIGHT / 2, -20);
  box(56, TOWER_HEIGHT, 46, metal, TOWER_X, TOWER_HEIGHT / 2, -20);

  // Bett (Y-Achse). Alles, was auf dem Bett liegt, hängt an dieser Gruppe und fährt mit.
  const bed = new THREE.Group();
  scene.add(bed);
  box(300, 14, 300, metalLight, 0, BED_TOP - 22, 0, bed);
  box(350, 8, 370, bedMaterial, 0, BED_TOP - 4, 0, bed);

  const workArea = new THREE.LineSegments(
    new THREE.EdgesGeometry(new THREE.PlaneGeometry(1, 1)),
    new THREE.LineBasicMaterial({ color: 0x4c8dff }));
  workArea.rotation.x = -Math.PI / 2;
  workArea.position.y = BED_TOP + 0.5;
  bed.add(workArea);

  const zFloor = new THREE.Mesh(
    new THREE.PlaneGeometry(1, 1),
    new THREE.MeshBasicMaterial({ color: 0xff4d4d, transparent: true, opacity: 0.16, side: THREE.DoubleSide, depthWrite: false }));
  zFloor.rotation.x = -Math.PI / 2;
  bed.add(zFloor);

  // Achsenkreuz am Nullpunkt des Arbeitsraums (vorn links auf dem Bett).
  const axes = new THREE.Group();
  const arrow = (dir, color) => axes.add(new THREE.ArrowHelper(dir, new THREE.Vector3(), 60, color, 14, 8));
  arrow(new THREE.Vector3(1, 0, 0), 0xe5484d);   // X
  arrow(new THREE.Vector3(0, 0, -1), 0x30a46c);  // Y (auf dem Bett nach hinten)
  arrow(new THREE.Vector3(0, 1, 0), 0x3e7bfa);   // Z
  bed.add(axes);

  // Querträger (Z-Achse) mit Werkzeugkopf (X-Achse).
  const gantry = new THREE.Group();
  scene.add(gantry);
  box(2 * TOWER_X + 56, 56, 46, metal, 0, 118, -20, gantry);
  const head = new THREE.Group();
  gantry.add(head);
  const headBody = box(74, 96, 64, headMaterial, 0, 68, TIP_Z + 2, head);
  const tip = new THREE.Mesh(new THREE.ConeGeometry(9, 20, 24), tipMaterial);
  tip.rotation.x = Math.PI;
  tip.position.set(0, 10, TIP_Z);
  tip.castShadow = true;
  head.add(tip);

  // Lot von der Spitze auf das Bett: macht die Höhe über dem Bett lesbar.
  const plumb = new THREE.Line(
    new THREE.BufferGeometry().setFromPoints([new THREE.Vector3(), new THREE.Vector3(0, -1, 0)]),
    new THREE.LineDashedMaterial({ color: 0xff8a1f, dashSize: 6, gapSize: 5 }));
  plumb.computeLineDistances();
  plumb.position.set(0, 0, TIP_Z);
  head.add(plumb);

  const target = { x: 140, y: 120, z: 150 };
  const shown = { ...target };
  let limits = { x: 320, y: 350, z: 330, minZ: 0 };
  let first = true;

  function layout() {
    const { x: lx, y: ly } = limits;
    workArea.scale.set(lx, ly, 1);
    zFloor.scale.set(lx, ly, 1);
    zFloor.position.y = BED_TOP + limits.minZ;
    zFloor.visible = limits.minZ > 0;
    axes.position.set(-lx / 2, BED_TOP + 1, ly / 2);
  }
  layout();

  function place() {
    // Steigt Y, liegt die Spitze weiter hinten auf dem Bett: das Bett fährt nach vorn.
    bed.position.z = TIP_Z + shown.y - limits.y / 2;
    gantry.position.y = BED_TOP + shown.z;
    head.position.x = shown.x - limits.x / 2;
    plumb.scale.y = Math.max(shown.z, 0.001);
  }

  function resize() {
    const { clientWidth: w, clientHeight: h } = canvas.parentElement;
    if (canvas.width !== Math.floor(w * renderer.getPixelRatio()) || canvas.height !== Math.floor(h * renderer.getPixelRatio())) {
      renderer.setSize(w, h, false);
      camera.aspect = w / h;
      camera.updateProjectionMatrix();
    }
  }

  renderer.setAnimationLoop(() => {
    resize();
    for (const axis of ['x', 'y', 'z'])
      shown[axis] += (target[axis] - shown[axis]) * 0.3;
    place();
    controls.update();
    renderer.render(scene, camera);
  });

  return {
    /** Position, wie die Maschine sie meldet; null-Werte bleiben unverändert. */
    setPosition(x, y, z) {
      if (x != null) target.x = x;
      if (y != null) target.y = y;
      if (z != null) target.z = z;
      if (first) {
        Object.assign(shown, target);
        first = false;
      }
    },
    setLimits(next) {
      limits = next;
      layout();
    },
    setHomed(homed) {
      headBody.material = homed ? headMaterial : headUnhomed;
    },
    /** Ein Aufruf je Zustandsänderung aus der Blazor-Seite. */
    update(x, y, z, nextLimits, homed) {
      this.setLimits(nextLimits);
      this.setHomed(homed);
      this.setPosition(x, y, z);
    },
    dispose() {
      renderer.setAnimationLoop(null);
      controls.dispose();
      renderer.dispose();
    },
    /** Angezeigte Position, für Tests der Ansicht. */
    shown: () => ({ ...shown, bedZ: bed.position.z, gantryY: gantry.position.y, headX: head.position.x }),
  };
}
