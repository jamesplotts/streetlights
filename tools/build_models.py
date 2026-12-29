#!/usr/bin/env python3
"""Procedural 3D model builder for the Streetlights mod.

Generates Models/streetlight-pole.obj in Blender coordinates
(+X right, +Y forward -> Unity +Z, +Z up -> Unity +Y), outward CCW winding.
"""
import math
import os

HERE = os.path.dirname(os.path.abspath(__file__))
MODELS_DIR = os.path.join(os.path.dirname(HERE), "Models")


class MeshBuilder:
    def __init__(self):
        self.verts = []
        self.norms = []
        self.uvs = []
        self.groups = {}  # mat -> list of ((v,t,n), (v,t,n), (v,t,n))

    def _add_v(self, p):
        self.verts.append(p)
        return len(self.verts)

    def _add_n(self, n):
        lx, ly, lz = n
        L = math.sqrt(lx * lx + ly * ly + lz * lz)
        if L > 1e-9:
            n = (lx / L, ly / L, lz / L)
        else:
            n = (0.0, 0.0, 1.0)
        self.norms.append(n)
        return len(self.norms)

    def _add_uv(self, uv):
        self.uvs.append(uv)
        return len(self.uvs)

    def add_tri(self, mat, p0, p1, p2, n0=None, n1=None, n2=None, uv_scale=1.0):
        ux, uy, uz = p1[0] - p0[0], p1[1] - p0[1], p1[2] - p0[2]
        vx, vy, vz = p2[0] - p0[0], p2[1] - p0[1], p2[2] - p0[2]
        fn = (uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx)
        if n0 is None:
            ni0 = ni1 = ni2 = self._add_n(fn)
        else:
            ni0 = self._add_n(n0)
            ni1 = self._add_n(n1)
            ni2 = self._add_n(n2)
        v0, v1, v2 = self._add_v(p0), self._add_v(p1), self._add_v(p2)
        t0 = self._add_uv((p0[0] * uv_scale, p0[2] * uv_scale))
        t1 = self._add_uv((p1[0] * uv_scale, p1[2] * uv_scale))
        t2 = self._add_uv((p2[0] * uv_scale, p2[2] * uv_scale))
        self.groups.setdefault(mat, []).append(((v0, t0, ni0), (v1, t1, ni1), (v2, t2, ni2)))

    def add_quad(self, mat, p0, p1, p2, p3, n0=None, n1=None, n2=None, n3=None, uv_scale=1.0):
        self.add_tri(mat, p0, p1, p2, n0, n1, n2, uv_scale)
        self.add_tri(mat, p0, p2, p3, n0, n2, n3, uv_scale)

    def add_box(self, mat, x0, x1, y0, y1, z0, z1, uv_scale=1.0):
        # 6 faces, outward CCW
        self.add_quad(mat, (x0, y0, z0), (x0, y1, z0), (x1, y1, z0), (x1, y0, z0), uv_scale=uv_scale)  # -Z
        self.add_quad(mat, (x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1), uv_scale=uv_scale)  # +Z
        self.add_quad(mat, (x0, y0, z0), (x1, y0, z0), (x1, y0, z1), (x0, y0, z1), uv_scale=uv_scale)  # -Y
        self.add_quad(mat, (x1, y1, z0), (x0, y1, z0), (x0, y1, z1), (x1, y1, z1), uv_scale=uv_scale)  # +Y
        self.add_quad(mat, (x0, y1, z0), (x0, y0, z0), (x0, y0, z1), (x0, y1, z1), uv_scale=uv_scale)  # -X
        self.add_quad(mat, (x1, y0, z0), (x1, y1, z0), (x1, y1, z1), (x1, y0, z1), uv_scale=uv_scale)  # +X

    def add_loft_z(self, mat, sections, segs=12, cap_bottom=True, cap_top=True, flip=False, uv_scale=1.0):
        """Circular loft along +Z. sections: list of (z, cx, cy, r) ordered low Z to high Z."""
        rings = []
        rnorms = []
        for k, (z, cx, cy, r) in enumerate(sections):
            # Estimate radial slope dz/dr for smooth normals
            if k == 0:
                dz = sections[1][0] - z
                dr = sections[1][3] - r
            elif k == len(sections) - 1:
                dz = z - sections[k - 1][0]
                dr = r - sections[k - 1][3]
            else:
                dz = sections[k + 1][0] - sections[k - 1][0]
                dr = sections[k + 1][3] - sections[k - 1][3]
            # Outward normal in (r, z) plane is (dz, -dr)
            nr, nz = dz, -dr
            if flip:
                nr, nz = -nr, -nz
            ring = []
            norm = []
            for i in range(segs):
                th = 2.0 * math.pi * i / segs
                ct, st = math.cos(th), math.sin(th)
                ring.append((cx + r * ct, cy + r * st, z))
                norm.append((nr * ct, nr * st, nz))
            rings.append(ring)
            rnorms.append(norm)

        for k in range(len(rings) - 1):
            r0, r1 = rings[k], rings[k + 1]
            n0, n1 = rnorms[k], rnorms[k + 1]
            for i in range(segs):
                j = (i + 1) % segs
                if not flip:
                    # (r0[i], r0[j], r1[j], r1[i]) -> outward normal (+theta x +Z = +radial)
                    self.add_quad(mat, r0[i], r0[j], r1[j], r1[i], n0[i], n0[j], n1[j], n1[i], uv_scale)
                else:
                    self.add_quad(mat, r0[j], r0[i], r1[i], r1[j], n0[j], n0[i], n1[i], n1[j], uv_scale)

        if cap_bottom:
            z, cx, cy, _ = sections[0]
            c = (cx, cy, z)
            n = (0.0, 0.0, 1.0 if flip else -1.0)
            r = rings[0]
            for i in range(segs):
                j = (i + 1) % segs
                if not flip:
                    self.add_tri(mat, c, r[j], r[i], n, n, n, uv_scale)
                else:
                    self.add_tri(mat, c, r[i], r[j], n, n, n, uv_scale)

        if cap_top:
            z, cx, cy, _ = sections[-1]
            c = (cx, cy, z)
            n = (0.0, 0.0, -1.0 if flip else 1.0)
            r = rings[-1]
            for i in range(segs):
                j = (i + 1) % segs
                if not flip:
                    self.add_tri(mat, c, r[i], r[j], n, n, n, uv_scale)
                else:
                    self.add_tri(mat, c, r[j], r[i], n, n, n, uv_scale)

    def add_tube(self, mat, pts, radius, segs=8, cap_start=True, cap_end=True, uv_scale=1.0):
        """Sweeps a circular pipe of given radius along a 3D polyline pts."""
        rings = []
        rnorms = []
        n_pts = len(pts)
        for k, p in enumerate(pts):
            if k == 0:
                t = _norm(_sub(pts[1], pts[0]))
            elif k == n_pts - 1:
                t = _norm(_sub(pts[-1], pts[-2]))
            else:
                t = _norm(_add(_norm(_sub(pts[k], pts[k - 1])), _norm(_sub(pts[k + 1], pts[k]))))
            # Build orthonormal frame (u, v) perpendicular to tangent t
            ref = (1.0, 0.0, 0.0) if abs(t[0]) < 0.8 else (0.0, 1.0, 0.0)
            u = _norm(_cross(t, ref))
            v = _norm(_cross(t, u))
            ring = []
            norm = []
            for i in range(segs):
                th = 2.0 * math.pi * i / segs
                ct, st = math.cos(th), math.sin(th)
                d = (u[0] * ct + v[0] * st, u[1] * ct + v[1] * st, u[2] * ct + v[2] * st)
                ring.append((p[0] + radius * d[0], p[1] + radius * d[1], p[2] + radius * d[2]))
                norm.append(d)
            rings.append(ring)
            rnorms.append(norm)

        for k in range(n_pts - 1):
            r0, r1 = rings[k], rings[k + 1]
            n0, n1 = rnorms[k], rnorms[k + 1]
            for i in range(segs):
                j = (i + 1) % segs
                # u x v = -t? Let's check: u = t x ref, v = t x u => u x v = (t x ref) x (t x (t x ref)) = +t!
                # So +theta around +t is i -> j; (+theta) x (+t) points outward!
                # Wait: (r0[j]-r0[i]) x (r1[i]-r0[i]) = (+theta) x (+t) -> outward!
                self.add_quad(mat, r0[i], r0[j], r1[j], r1[i], n0[i], n0[j], n1[j], n1[i], uv_scale)

        if cap_start:
            t0 = _norm(_sub(pts[0], pts[1]))
            r = rings[0]
            for i in range(segs):
                j = (i + 1) % segs
                self.add_tri(mat, pts[0], r[j], r[i], t0, t0, t0, uv_scale)
        if cap_end:
            t1 = _norm(_sub(pts[-1], pts[-2]))
            r = rings[-1]
            for i in range(segs):
                j = (i + 1) % segs
                self.add_tri(mat, pts[-1], r[i], r[j], t1, t1, t1, uv_scale)

    def write_obj(self, path):
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8") as f:
            f.write("# Streetlights mod - 1940s-50s gooseneck streetlight pole\n")
            for x, y, z in self.verts:
                f.write(f"v {x:.5f} {y:.5f} {z:.5f}\n")
            for u, v in self.uvs:
                f.write(f"vt {u:.5f} {v:.5f}\n")
            for nx, ny, nz in self.norms:
                f.write(f"vn {nx:.5f} {ny:.5f} {nz:.5f}\n")
            for mat, tris in self.groups.items():
                f.write(f"usemtl {mat}\n")
                for a, b, c in tris:
                    f.write(f"f {a[0]}/{a[1]}/{a[2]} {b[0]}/{b[1]}/{b[2]} {c[0]}/{c[1]}/{c[2]}\n")


def _sub(a, b):
    return (a[0] - b[0], a[1] - b[1], a[2] - b[2])


def _add(a, b):
    return (a[0] + b[0], a[1] + b[1], a[2] + b[2])


def _cross(a, b):
    return (
        a[1] * b[2] - a[2] * b[1],
        a[2] * b[0] - a[0] * b[2],
        a[0] * b[1] - a[1] * b[0],
    )


def _norm(a):
    L = math.sqrt(a[0] * a[0] + a[1] * a[1] + a[2] * a[2])
    return (a[0] / L, a[1] / L, a[2] / L) if L > 1e-9 else (0.0, 0.0, 1.0)


def build_streetlight_pole():
    """1940s-1950s rural Appalachian wooden utility streetlight pole (8.2 m tall).

    Sweeping gooseneck mast arm reaches +2.40 m along +Y (Unity +Z).
    Shallow flared radial-wave reflector hood at Z = 7.42..7.56 m with a large,
    prominent exposed frosted teardrop glass globe hanging cleanly BELOW the rim
    (Z = 6.94..7.44 m) so the glowing light source is clearly visible from every angle.
    """
    mb = MeshBuilder()

    # 1. Tapered creosote timber utility pole (buried 0.60 m below ground for slopes)
    mb.add_loft_z("timber", [
        (-0.60, 0.0, 0.0, 0.155),
        ( 2.00, 0.0, 0.0, 0.138),
        ( 5.00, 0.0, 0.0, 0.120),
        ( 8.20, 0.0, 0.0, 0.102),
    ], segs=12, cap_bottom=True, cap_top=True, uv_scale=0.45)

    # 2. Pole hardware: weather cap, mounting collars, relay box, conduit riser
    mb.add_loft_z("iron", [
        (8.16, 0.0, 0.0, 0.110),
        (8.26, 0.0, 0.0, 0.110),
        (8.31, 0.0, 0.0, 0.055),
    ], segs=12, cap_bottom=True, cap_top=True)
    # Upper and lower mounting clamp bands
    mb.add_loft_z("iron", [
        (7.42, 0.0, 0.0, 0.122),
        (7.60, 0.0, 0.0, 0.122),
    ], segs=12)
    mb.add_loft_z("iron", [
        (6.50, 0.0, 0.0, 0.126),
        (6.66, 0.0, 0.0, 0.126),
    ], segs=12)
    # Switch / relay box at eye level + conduit riser up the pole
    mb.add_box("iron", -0.11, 0.11, 0.11, 0.23, 1.65, 2.06)
    mb.add_tube("iron", [(0.0, 0.145, 2.04), (0.0, 0.135, 7.50)], radius=0.022, segs=8)

    # 3. Sweeping gooseneck mast arm reaching +2.40 m along +Y
    arm_pts = [
        (0.0, 0.08, 7.52),
        (0.0, 0.45, 7.66),
        (0.0, 0.95, 7.84),
        (0.0, 1.48, 7.96),
        (0.0, 1.96, 7.98),
        (0.0, 2.26, 7.88),
        (0.0, 2.40, 7.68),
    ]
    mb.add_tube("iron", arm_pts, radius=0.042, segs=10)

    # Diagonal iron brace strut supporting the mast arm
    mb.add_tube("iron", [
        (0.0, 0.09, 6.58),
        (0.0, 0.78, 7.36),
        (0.0, 1.44, 7.94),
    ], radius=0.026, segs=8)

    # Cast-iron pendant fitter bell at the tip of the gooseneck
    mb.add_loft_z("iron", [
        (7.54, 0.0, 2.40, 0.095),
        (7.64, 0.0, 2.40, 0.075),
        (7.72, 0.0, 2.40, 0.055),
    ], segs=12)

    # 4. Shallow flared radial-wave reflector hood (only 14 cm tall, wide flare so globe hangs exposed)
    # Outer dark-green porcelain enamel top
    mb.add_loft_z("shade_outer", [
        (7.42, 0.0, 2.40, 0.33),
        (7.46, 0.0, 2.40, 0.26),
        (7.51, 0.0, 2.40, 0.16),
        (7.56, 0.0, 2.40, 0.09),
    ], segs=16, cap_bottom=False, cap_top=True)
    # Inner white-enamel underside (flipped normals facing down to reflect warm light)
    mb.add_loft_z("shade_inner", [
        (7.415, 0.0, 2.40, 0.325),
        (7.455, 0.0, 2.40, 0.255),
        (7.505, 0.0, 2.40, 0.155),
    ], segs=16, cap_bottom=False, cap_top=False, flip=True)

    # 5. Prominent exposed frosted teardrop glass globe hanging cleanly BELOW the reflector rim!
    #    Spans Z = 6.94 .. 7.44 m (50 cm tall, 35 cm wide) -> unmistakably visible from every angle.
    mb.add_loft_z("lamp_globe", [
        (6.94, 0.0, 2.40, 0.025),
        (6.99, 0.0, 2.40, 0.082),
        (7.08, 0.0, 2.40, 0.138),
        (7.20, 0.0, 2.40, 0.174),
        (7.32, 0.0, 2.40, 0.172),
        (7.40, 0.0, 2.40, 0.145),
        (7.44, 0.0, 2.40, 0.115),
    ], segs=16, cap_bottom=True, cap_top=True)

    return mb


if __name__ == "__main__":
    pole = build_streetlight_pole()
    out_path = os.path.join(MODELS_DIR, "streetlight-pole.obj")
    pole.write_obj(out_path)
    total_tris = sum(len(t) for t in pole.groups.values())
    print(f"Wrote {out_path}: {len(pole.verts)} verts, {total_tris} tris, materials={list(pole.groups.keys())}")
