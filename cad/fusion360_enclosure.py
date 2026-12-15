"""Fusion 360 API Script: BeyBlade X Scorer Enclosure Generator.

Imports a PCB STEP (.stp / .step) file, reads its bounding box, and generates
parametric Bottom_Case and Top_Case components with LCD and button cutouts.

How to run in Fusion 360:
1. Open Fusion 360 -> Utilities -> Scripts and Add-Ins (Shift+S).
2. Click the '+' next to "My Scripts" -> select this script's folder, or
   create a new script and paste this code.
3. Click "Run" and select your PCB .stp/.step file when prompted.
"""

import adsk.core
import adsk.fusion
import traceback

# ==============================================================================
# PARAMETERS (all dimensions in mm; Fusion 360 API internally uses cm)
# ==============================================================================
PARAMS = {
    "wall_thickness": 1.6,      # Shell wall thickness
    "pcb_clearance": 0.3,       # XY clearance around PCB
    "bottom_cavity_h": 4.5,     # Space below PCB (e.g. CR2032 holder / solder joints)
    "top_cavity_h": 5.5,        # Space above PCB (LCD + tactile switches)
    "corner_radius": 3.0,       # Outer XY corner fillet radius
    "lip_height": 1.2,          # Interlocking lip height between top and bottom
    "lip_clearance": 0.15,      # Fit clearance for interlocking lip

    # LCD Window cutout on Top Case (relative to PCB center)
    "lcd_width": 30.5,          # KHM1207A-LCM ~30x21 mm (+0.5mm clearance)
    "lcd_height": 21.5,
    "lcd_offset_x": 0.0,
    "lcd_offset_y": 2.0,

    # Left & Right Tactile Switch cutouts on Top Case (relative to PCB center)
    "btn_diameter": 6.5,        # Button cap / plunger hole diameter
    "btn_l_x": -18.0,
    "btn_l_y": -12.0,
    "btn_r_x": 18.0,
    "btn_r_y": -12.0,
}


def mm(val: float) -> float:
    """Convert millimeters to Fusion 360 internal centimeters."""
    return val * 0.1


def create_centered_rect(sketch: adsk.fusion.Sketch, cx: float, cy: float, w: float, h: float):
    """Draw a centered rectangle on the given sketch (coordinates in cm)."""
    lines = sketch.sketchCurves.sketchLines
    p1 = adsk.core.Point3D.create(cx - w / 2.0, cy - h / 2.0, 0)
    p2 = adsk.core.Point3D.create(cx + w / 2.0, cy + h / 2.0, 0)
    return lines.addTwoPointRectangle(p1, p2)


def fillet_vertical_edges(body: adsk.fusion.BRepBody, comp: adsk.fusion.Component, radius_cm: float):
    """Apply fillet to all vertical edges of a body."""
    if radius_cm <= 0:
        return
    edge_coll = adsk.core.ObjectCollection.create()
    for edge in body.edges:
        p1 = edge.startVertex.geometry
        p2 = edge.endVertex.geometry
        if abs(p1.x - p2.x) < 1e-4 and abs(p1.y - p2.y) < 1e-4 and abs(p1.z - p2.z) > 1e-4:
            edge_coll.add(edge)
    if edge_coll.count > 0:
        fillets = comp.features.filletFeatures
        f_input = fillets.createInput()
        f_input.addConstantRadiusEdgeSet(edge_coll, adsk.core.ValueInput.createByReal(radius_cm), True)
        fillets.add(f_input)


def run(context):
    ui = None
    try:
        app = adsk.core.Application.get()
        ui = app.userInterface
        design = adsk.fusion.Design.cast(app.activeProduct)
        if not design:
            ui.messageBox("No active Fusion 360 design found.")
            return

        # 1. Prompt user to select the PCB STEP file
        file_dlg = ui.createFileDialog()
        file_dlg.isMultiSelectEnabled = False
        file_dlg.title = "Select PCB STEP (.stp / .step) File"
        file_dlg.filter = "STEP Files (*.stp;*.step);;All Files (*.*)"
        if file_dlg.showOpen() != adsk.core.DialogResults.DialogOK:
            return
        stp_path = file_dlg.filename

        root = design.rootComponent
        import_mgr = app.importManager
        stp_opts = import_mgr.createSTEPImportOptions(stp_path)
        import_mgr.importToTarget(stp_opts, root)

        # 2. Measure imported PCB bounding box
        bbox = root.boundingBox
        pcb_min_x, pcb_min_y, pcb_min_z = bbox.minPoint.x, bbox.minPoint.y, bbox.minPoint.z
        pcb_max_x, pcb_max_y, pcb_max_z = bbox.maxPoint.x, bbox.maxPoint.y, bbox.maxPoint.z

        pcb_cx = (pcb_min_x + pcb_max_x) / 2.0
        pcb_cy = (pcb_min_y + pcb_max_y) / 2.0
        pcb_w = pcb_max_x - pcb_min_x
        pcb_h = pcb_max_y - pcb_min_y

        wall = mm(PARAMS["wall_thickness"])
        clr = mm(PARAMS["pcb_clearance"])
        bot_cav = mm(PARAMS["bottom_cavity_h"])
        top_cav = mm(PARAMS["top_cavity_h"])
        r_corner = mm(PARAMS["corner_radius"])

        inner_w = pcb_w + 2.0 * clr
        inner_h = pcb_h + 2.0 * clr
        outer_w = inner_w + 2.0 * wall
        outer_h = inner_h + 2.0 * wall

        # 3. Create Bottom_Case Component
        bot_occ = root.occurrences.addNewComponent(adsk.core.Matrix3D.create())
        bot_comp = bot_occ.component
        bot_comp.name = "Bottom_Case"

        planes = bot_comp.constructionPlanes
        xy_plane = bot_comp.xYConstructionPlane

        # Bottom outer base plane (at pcb_min_z - bot_cav - wall)
        bot_base_z = pcb_min_z - bot_cav - wall
        plane_in = planes.createInput()
        plane_in.setByOffset(xy_plane, adsk.core.ValueInput.createByReal(bot_base_z))
        bot_plane = planes.add(plane_in)

        # Extrude outer block up to pcb_max_z
        bot_total_h = (pcb_max_z - bot_base_z)
        sk_bot = bot_comp.sketches.add(bot_plane)
        create_centered_rect(sk_bot, pcb_cx, pcb_cy, outer_w, outer_h)
        ext_bot = bot_comp.features.extrudeFeatures
        bot_body = ext_bot.addSimple(
            sk_bot.profiles.item(0),
            adsk.core.ValueInput.createByReal(bot_total_h),
            adsk.fusion.FeatureOperations.NewBodyFeatureOperation
        ).bodies.item(0)
        fillet_vertical_edges(bot_body, bot_comp, r_corner)

        # Cut inner cavity from (bot_base_z + wall) upwards
        cav_plane_in = planes.createInput()
        cav_plane_in.setByOffset(xy_plane, adsk.core.ValueInput.createByReal(bot_base_z + wall))
        cav_plane = planes.add(cav_plane_in)
        sk_bot_cav = bot_comp.sketches.add(cav_plane)
        create_centered_rect(sk_bot_cav, pcb_cx, pcb_cy, inner_w, inner_h)
        ext_bot.addSimple(
            sk_bot_cav.profiles.item(0),
            adsk.core.ValueInput.createByReal(bot_total_h),
            adsk.fusion.FeatureOperations.CutFeatureOperation
        )

        # 4. Create Top_Case Component
        top_occ = root.occurrences.addNewComponent(adsk.core.Matrix3D.create())
        top_comp = top_occ.component
        top_comp.name = "Top_Case"

        top_planes = top_comp.constructionPlanes
        top_xy = top_comp.xYConstructionPlane

        # Top Case starts at pcb_max_z and goes up by (top_cav + wall)
        top_base_z = pcb_max_z
        top_total_h = top_cav + wall
        t_plane_in = top_planes.createInput()
        t_plane_in.setByOffset(top_xy, adsk.core.ValueInput.createByReal(top_base_z))
        t_plane = top_planes.add(t_plane_in)

        sk_top = top_comp.sketches.add(t_plane)
        create_centered_rect(sk_top, pcb_cx, pcb_cy, outer_w, outer_h)
        ext_top = top_comp.features.extrudeFeatures
        top_body = ext_top.addSimple(
            sk_top.profiles.item(0),
            adsk.core.ValueInput.createByReal(top_total_h),
            adsk.fusion.FeatureOperations.NewBodyFeatureOperation
        ).bodies.item(0)
        fillet_vertical_edges(top_body, top_comp, r_corner)

        # Cut inner cavity up to top_cav
        sk_top_cav = top_comp.sketches.add(t_plane)
        create_centered_rect(sk_top_cav, pcb_cx, pcb_cy, inner_w, inner_h)
        ext_top.addSimple(
            sk_top_cav.profiles.item(0),
            adsk.core.ValueInput.createByReal(top_cav),
            adsk.fusion.FeatureOperations.CutFeatureOperation
        )

        # 5. Cut LCD Window & Button Holes on Top Face
        top_face_z = top_base_z + top_total_h
        cut_plane_in = top_planes.createInput()
        cut_plane_in.setByOffset(top_xy, adsk.core.ValueInput.createByReal(top_face_z))
        cut_plane = top_planes.add(cut_plane_in)

        sk_cut = top_comp.sketches.add(cut_plane)
        # LCD Window
        create_centered_rect(
            sk_cut,
            pcb_cx + mm(PARAMS["lcd_offset_x"]),
            pcb_cy + mm(PARAMS["lcd_offset_y"]),
            mm(PARAMS["lcd_width"]),
            mm(PARAMS["lcd_height"]),
        )
        # Left & Right Buttons
        circles = sk_cut.sketchCurves.sketchCircles
        btn_r = mm(PARAMS["btn_diameter"]) / 2.0
        circles.addByCenterRadius(
            adsk.core.Point3D.create(pcb_cx + mm(PARAMS["btn_l_x"]), pcb_cy + mm(PARAMS["btn_l_y"]), 0),
            btn_r
        )
        circles.addByCenterRadius(
            adsk.core.Point3D.create(pcb_cx + mm(PARAMS["btn_r_x"]), pcb_cy + mm(PARAMS["btn_r_y"]), 0),
            btn_r
        )

        for prof in sk_cut.profiles:
            ext_top.addSimple(
                prof,
                adsk.core.ValueInput.createByReal(-wall - mm(1.0)),
                adsk.fusion.FeatureOperations.CutFeatureOperation
            )

        ui.messageBox(
            f"Enclosure generated!\n"
            f"PCB Size: {pcb_w * 10:.2f} x {pcb_h * 10:.2f} mm\n"
            f"Adjust PARAMS in script or edit sketches in timeline."
        )

    except Exception:
        if ui:
            ui.messageBox("Failed:\n{}".format(traceback.format_exc()))
