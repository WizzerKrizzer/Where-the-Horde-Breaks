"""Builds the Prehistoric Shaman and his 3D staff for Unity (Resources/Mixamo/shaman.fbx,
shaman-tex.png, shaman-staff.fbx, shaman-staff-tex.png).

Run in Blender 5.2:
    blender -b --factory-startup -P Tools/Animation/meshy/build_shaman.py
"""
import bpy
import json
import math
import os
import sys
from mathutils import Matrix, Vector

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
ART = os.path.join(ROOT, "Art", "Shaman")
ANIM_DIR = os.path.join(ART, "Animations")
STAFF_DIR = os.path.join(ART, "Staff_FBX", "Meshy_AI_model_20261216_image-to-3d-texture_fbx")
OUT_DIR = os.path.join(ROOT, "Assets", "Resources", "Mixamo")
os.makedirs(OUT_DIR, exist_ok=True)

FPS = 30
P = "mixamorig:"


def import_fbx(path):
    before = set(bpy.data.objects)
    acts_before = set(bpy.data.actions)
    bpy.ops.import_scene.fbx(filepath=path)
    bpy.context.scene.render.fps = FPS
    return (
        [o for o in bpy.data.objects if o not in before],
        [a for a in bpy.data.actions if a not in acts_before],
    )


def remove_objs(objs):
    for o in objs:
        if o.name in bpy.data.objects:
            bpy.data.objects.remove(o, do_unlink=True)


def rot3(m):
    r = m.to_3x3()
    for i in range(3):
        col = Vector((r[0][i], r[1][i], r[2][i])).normalized()
        r[0][i], r[1][i], r[2][i] = col
    return r


def swing(a, b):
    return a.normalized().rotation_difference(b.normalized()).to_matrix()


def build_shaman():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.render.fps = FPS

    skin_path = os.path.join(ANIM_DIR, "shaman_rigged.fbx")
    objs, acts = import_fbx(skin_path)
    arm = next(o for o in objs if o.type == "ARMATURE")
    body = next(o for o in objs if o.type == "MESH")
    for a in acts:
        bpy.data.actions.remove(a)
    if arm.animation_data:
        arm.animation_data.action = None
    arm.name = "shaman"
    body.name = "ShamanBody"

    # Light decimation for low-poly facets & runtime performance (10k -> ~4.5k tris).
    bpy.context.view_layer.objects.active = body
    dec = body.modifiers.new(name="Decimate", type="DECIMATE")
    dec.ratio = 0.45
    dec.use_collapse_triangulate = True
    bpy.ops.object.modifier_apply(modifier=dec.name)

    W = arm.matrix_world.copy()
    W_rot = rot3(W)

    # Add RightHandProp bone in the right fist for attaching the 3D staff.
    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.mode_set(mode="EDIT")
    eb_hand = arm.data.edit_bones[P + "RightHand"]
    prop = arm.data.edit_bones.new(P + "RightHandProp")
    prop.parent = eb_hand
    prop.use_connect = False
    head, tail = eb_hand.head.copy(), eb_hand.tail.copy()
    prop.head = head + (tail - head) * 0.55
    prop.tail = prop.head + (tail - head) * 0.55
    prop.roll = eb_hand.roll
    bpy.ops.object.mode_set(mode="OBJECT")

    # Estimate bind-pose forward direction from feet to toes (same as ShamanVisual.EstimateAhead).
    # In Unity, ShamanVisual.AttachStaff() aligns the staff's local +Z (crystal tip) along `ahead`
    # (natural sword/staff grip: crystal out the thumb/top side of the fist!).
    lf_w = W @ arm.data.bones[P + "LeftFoot"].head_local
    rf_w = W @ arm.data.bones[P + "RightFoot"].head_local
    lt_w = W @ arm.data.bones[P + "LeftToeBase"].head_local
    rt_w = W @ arm.data.bones[P + "RightToeBase"].head_local
    ahead_w = (lt_w + rt_w) - (lf_w + rf_w)
    ahead_w.z = 0.0
    staff_bind_dir = ahead_w.normalized() if ahead_w.length > 1e-5 else Vector((0.0, -1.0, 0.0))

    # Clench the right hand into a fist around the staff grip (same idea as build_brute.py's clench),
    # keeping the wrist untouched so it stays joined cleanly to the forearm.
    rh_vg = body.vertex_groups.get(P + "RightHand")
    if rh_vg is not None:
        body_to_w = body.matrix_world.copy()
        w_to_body = body_to_w.inverted()
        wrist_w = W @ arm.data.bones[P + "RightHand"].head_local
        hand_tail_w = W @ arm.data.bones[P + "RightHand"].tail_local
        grip_w = W @ arm.data.bones[P + "RightHandProp"].head_local
        hand_span = hand_tail_w - wrist_w
        span_len2 = max(1e-6, hand_span.length_squared)
        fist_radius = 0.030
        fist_half = 0.032
        for v in body.data.vertices:
            w_hand = 0.0
            for g in v.groups:
                if g.group == rh_vg.index:
                    w_hand = g.weight
                    break
            if w_hand <= 0.01:
                continue
            pw = body_to_w @ v.co
            from_wrist = max(0.0, min(1.0, (pw - wrist_w).dot(hand_span) / span_len2))
            t = w_hand * max(0.0, min(1.0, (from_wrist - 0.15) * 1.5))
            if t <= 0.0:
                continue
            rel = pw - grip_w
            along = rel.dot(staff_bind_dir)
            radial = rel - staff_bind_dir * along
            rlen = radial.length
            clamped_along = max(-fist_half, min(fist_half, along))
            clamped_radial = radial * (min(rlen, fist_radius) / max(rlen, 1e-6))
            squeezed = grip_w + staff_bind_dir * clamped_along + clamped_radial
            v.co = w_to_body @ (pw.lerp(squeezed, t))

    REST = {b.name: b.matrix_local.copy() for b in arm.data.bones}
    REST_W_ROT = {b.name: W_rot @ rot3(b.matrix_local) for b in arm.data.bones}
    PARENT = {b.name: (b.parent.name if b.parent else None) for b in arm.data.bones}
    ORDER = [b.name for b in arm.data.bones]
    for pb in arm.pose.bones:
        pb.rotation_mode = "QUATERNION"

    hips_t = W @ REST[P + "Hips"].translation
    toe_names = [P + n for n in ("LeftToeBase", "RightToeBase") if (P + n) in arm.data.bones]
    if not toe_names:
        toe_names = [P + n for n in ("LeftFoot", "RightFoot") if (P + n) in arm.data.bones]
    floor_t = min((W @ arm.data.bones[n].head_local).z for n in toe_names)

    def solve(world_rot, hip_arm):
        posed, basis = {}, {}
        for name in ORDER:
            p = PARENT[name]
            rest_rel = REST[name] if p is None else REST[p].inverted() @ REST[name]
            inherited = rest_rel if p is None else posed[p] @ rest_rel
            if name in world_rot:
                m = (W_rot.transposed() @ world_rot[name]).to_4x4()
                m.translation = hip_arm if p is None else inherited.translation
            else:
                m = inherited.copy()
                if p is None:
                    m.translation = hip_arm
            posed[name] = m
            loc, q, _ = (inherited.inverted() @ m).decompose()
            basis[name] = (loc if p is None else Vector((0, 0, 0)), q)
        return basis

    def apply_orc_staff_carry(world_rot, phase):
        """Poses the right arm & wrist in Walk so the Shaman carries his staff like the Orc Brute:
        elbow bent at waist height, gentle stride swing, staff angled forward-and-up (~38 deg)
        and slightly outward so it never drags into the ground or clips the body."""
        c = math.cos(2.0 * math.pi * phase)

        arm_name = P + "RightArm"
        fore_name = P + "RightForeArm"
        hand_name = P + "RightHand"

        # 1) Upper arm: tucked near body with clear hip clearance, slightly forward, gentle walk swing.
        rest_arm_rot = REST_W_ROT[arm_name]
        rest_arm_dir = Vector((rest_arm_rot[0][1], rest_arm_rot[1][1], rest_arm_rot[2][1])).normalized()
        target_arm_dir = Vector((-0.34, -0.16 - 0.14 * c, -0.92)).normalized()
        arm_rot = swing(rest_arm_dir, target_arm_dir) @ rest_arm_rot
        world_rot[arm_name] = arm_rot

        # 2) Forearm: bent forward naturally at waist/hip height with subtle bob.
        rest_fore_rot = REST_W_ROT[fore_name]
        inherited_fore_rot = arm_rot @ rest_arm_rot.transposed() @ rest_fore_rot
        inherited_fore_dir = Vector((inherited_fore_rot[0][1], inherited_fore_rot[1][1], inherited_fore_rot[2][1])).normalized()
        target_fore_dir = Vector((-0.18, -0.94, -0.08 + 0.08 * c)).normalized()
        fore_rot = swing(inherited_fore_dir, target_fore_dir) @ inherited_fore_rot
        world_rot[fore_name] = fore_rot

        # 3) Wrist/Hand: natural sword/staff grip pointing ~45 deg forward-and-up (crystal toward head height).
        rest_hand_rot = REST_W_ROT[hand_name]
        inherited_hand_rot = fore_rot @ rest_fore_rot.transposed() @ rest_hand_rot
        cur_staff_dir = (inherited_hand_rot @ rest_hand_rot.transposed() @ staff_bind_dir).normalized()
        target_staff_dir = Vector((-0.16, -0.68, 0.71 + 0.05 * c)).normalized()
        hand_rot = swing(cur_staff_dir, target_staff_dir) @ inherited_hand_rot
        world_rot[hand_name] = hand_rot

    def retarget(path, frame_start=None, frame_end=None, keep_xy=False, carry_staff=False):
        s_objs, s_acts = import_fbx(path)
        src = next(o for o in s_objs if o.type == "ARMATURE")
        act = s_acts[0]
        src.animation_data_create()
        src.animation_data.action = act
        if act.slots:
            src.animation_data.action_slot = act.slots[0]
        Ws = src.matrix_world.copy()
        Ws_rot = rot3(Ws)
        names = [n for n in ORDER if n in src.data.bones]
        srest = {n: Ws_rot @ rot3(src.data.bones[n].matrix_local) for n in names}
        srest_hips = Ws @ src.data.bones[P + "Hips"].head_local
        sfloor = min((Ws @ src.data.bones[n].head_local).z for n in toe_names if n in src.data.bones)
        ratio = (hips_t.z - floor_t) / max(1e-6, srest_hips.z - sfloor)
        align = {
            n: swing((W_rot @ REST[n].to_3x3()).col[1], srest[n].col[1]) @ W_rot @ REST[n].to_3x3()
            for n in names
        }
        W_inv = W.inverted()
        f0, f1 = int(act.frame_range[0]), int(act.frame_range[1])
        if frame_start is not None:
            f0 = max(f0, frame_start)
        if frame_end is not None:
            f1 = min(f1, frame_end)

        out, travel = [], []
        first_hips_xy = None
        span_frames = max(1, f1 - f0)
        for f in range(f0, f1 + 1):
            scene.frame_set(f)
            world_rot = {
                n: Ws_rot @ rot3(src.pose.bones[n].matrix) @ srest[n].transposed() @ align[n]
                for n in names
            }
            if carry_staff:
                apply_orc_staff_carry(world_rot, (f - f0) / span_frames)
            hips = Ws @ src.pose.bones[P + "Hips"].matrix.translation
            if first_hips_xy is None:
                first_hips_xy = Vector((hips.x, hips.y))
            dxy = (Vector((hips.x, hips.y)) - first_hips_xy) * ratio
            travel.append(dxy)
            if keep_xy:
                hip_world = Vector((hips_t.x + dxy.x, hips_t.y + dxy.y, hips.z * ratio))
            else:
                hip_world = Vector((hips_t.x, hips_t.y, hips.z * ratio))
            out.append(solve(world_rot, W_inv @ hip_world))

        remove_objs(s_objs)
        for a in s_acts:
            if a.name in bpy.data.actions:
                bpy.data.actions.remove(a)
        return out, travel

    def write_action(name, frames):
        act = bpy.data.actions.new(name)
        act.use_fake_user = True
        arm.animation_data_create()
        arm.animation_data.action = act
        arm.animation_data.action_slot = act.slots.new(id_type="OBJECT", name=arm.name)
        n = len(frames)
        for bone in ORDER:
            base = f'pose.bones["{bone}"]'
            prev, qs = None, []
            for fr in frames:
                q = fr[bone][1].copy()
                if prev is not None and q.dot(prev) < 0:
                    q.negate()
                qs.append(q)
                prev = q
            for i in range(3):
                fc = act.fcurve_ensure_for_datablock(arm, base + ".location", index=i)
                fc.keyframe_points.add(n)
                fc.keyframe_points.foreach_set(
                    "co", [v for k in range(n) for v in (k + 1, frames[k][bone][0][i])]
                )
            for i in range(4):
                fc = act.fcurve_ensure_for_datablock(arm, base + ".rotation_quaternion", index=i)
                fc.keyframe_points.add(n)
                fc.keyframe_points.foreach_set(
                    "co", [v for k in range(n) for v in (k + 1, qs[k][i])]
                )
        arm.animation_data.action = None
        return act

    # Clips:
    # - Idle: calm ready stance from first 16 frames of shaman_attack
    # - Walk: Monster Walk (full loop)
    # - Heal: Trimmed Sword Shout (frames 14..84: raise staff, shout, lower cleanly)
    # - Attack: shaman_attack (frames 1..68: thrust staff forward + laser window + recover)
    # - 3 Deaths (excluding shaman_death_dead with arm spin):
    #   DeathBack, DeathForward, DeathBlown
    clip_specs = [
        ("Idle", os.path.join(ANIM_DIR, "shaman_attack.fbx"), 1, 16, False, False),
        ("Walk", os.path.join(ANIM_DIR, "shaman_monster_walk.fbx"), None, None, False, True),
        ("Heal", os.path.join(ANIM_DIR, "shaman_sword_shout.fbx"), 14, 84, False, False),
        ("Attack", os.path.join(ANIM_DIR, "shaman_attack.fbx"), 1, 68, False, False),
        ("DeathBack", os.path.join(ANIM_DIR, "shaman_death_back.fbx"), None, None, False, False),
        ("DeathForward", os.path.join(ANIM_DIR, "shaman_death_forward.fbx"), None, None, False, False),
        ("DeathBlown", os.path.join(ANIM_DIR, "shaman_death_blown.fbx"), None, None, False, False),
    ]

    report = {"tris": len(body.data.polygons)}
    for name, path, f0, f1, keep_xy, carry_staff in clip_specs:
        frames, travel = retarget(path, f0, f1, keep_xy, carry_staff=carry_staff)
        write_action(name, frames)
        secs = len(frames) / FPS
        dist = (travel[-1] - travel[0]).length if len(travel) >= 2 else 0.0
        report[name] = {
            "frames": len(frames),
            "seconds": round(secs, 3),
            "ground_travel": round(dist, 4),
            "ground_speed": round(dist / max(1e-6, secs), 4),
        }

    to_world = body.matrix_world
    zs = [(to_world @ v.co).z for v in body.data.vertices]
    report["height"] = round(max(zs) - min(zs), 4)

    # Save texture at 512x512 for crisp slightly-pixelated stylized look.
    tex_out = os.path.join(OUT_DIR, "shaman-tex.png")
    img = next((i for i in bpy.data.images if i.size[0] > 0), None)
    if img:
        img.scale(512, 512)
        img.filepath_raw = tex_out
        img.file_format = "PNG"
        img.save()

    fbx_out = os.path.join(OUT_DIR, "shaman.fbx")
    bpy.ops.object.select_all(action="DESELECT")
    arm.select_set(True)
    body.select_set(True)
    bpy.ops.export_scene.fbx(
        filepath=fbx_out,
        use_selection=True,
        object_types={"ARMATURE", "MESH"},
        add_leaf_bones=False,
        bake_anim=True,
        bake_anim_use_all_actions=True,
        bake_anim_use_nla_strips=False,
        bake_anim_force_startend_keying=True,
        bake_anim_simplify_factor=0.0,
        apply_scale_options="FBX_SCALE_UNITS",
        path_mode="STRIP",
    )
    print("SHAMAN", json.dumps(report))


def build_staff():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    staff_fbx = os.path.join(STAFF_DIR, "Meshy_AI_model_20261216_image-to-3d-texture.fbx")
    objs, _ = import_fbx(staff_fbx)
    mesh_obj = next(o for o in objs if o.type == "MESH")
    mesh_obj.name = "ShamanStaff"

    bpy.context.view_layer.objects.active = mesh_obj
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    # Light decimation for low-poly facets (~3.1k -> ~1.2k tris).
    dec = mesh_obj.modifiers.new(name="Decimate", type="DECIMATE")
    dec.ratio = 0.40
    dec.use_collapse_triangulate = True
    bpy.ops.object.modifier_apply(modifier=dec.name)

    # Center XY and place origin at the hand grip (about 40% up from bottom).
    # Staff height is 1.0 along Blender Z (-0.5..+0.5); crystal is at +0.5.
    # Shift Z by +0.10 so grip is at Z=0, bottom at -0.40, crystal tip at +0.60.
    zs = [v.co.z for v in mesh_obj.data.vertices]
    z_min, z_max = min(zs), max(zs)
    h = max(1e-5, z_max - z_min)
    grip_z = z_min + h * 0.40
    for v in mesh_obj.data.vertices:
        v.co.z = (v.co.z - grip_z) / h  # normalized length 1.0, grip at 0, tip at +0.60

    # Save staff texture at 512x512.
    tex_out = os.path.join(OUT_DIR, "shaman-staff-tex.png")
    img = next((i for i in bpy.data.images if i.size[0] > 0), None)
    if img:
        img.scale(512, 512)
        img.filepath_raw = tex_out
        img.file_format = "PNG"
        img.save()

    fbx_out = os.path.join(OUT_DIR, "shaman-staff.fbx")
    bpy.ops.object.select_all(action="DESELECT")
    mesh_obj.select_set(True)
    bpy.ops.export_scene.fbx(
        filepath=fbx_out,
        use_selection=True,
        object_types={"MESH"},
        apply_scale_options="FBX_SCALE_UNITS",
        path_mode="STRIP",
    )
    print("STAFF", json.dumps({"tris": len(mesh_obj.data.polygons), "tip_y": 0.60, "bottom_y": -0.40}))


build_shaman()
build_staff()
