"""Build the stand-only WingMan helper package. No third-party model files.
This produces a test package in artifacts. It never writes to the simulator.
"""
from pathlib import Path
import json
import uuid
from zipfile import ZipFile, ZIP_DEFLATED
from tempfile import TemporaryDirectory
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
PACKAGE = "wingman-jetway-lab"
# Local SimConnect capture at OMDB: XYZ metres from ExitDoorRelativePos.
# Wing span is in feet. Contact geometry and parked datum heights are estimates.
PROFILES = {
    "A321-CEO": (122, -1.906, .914, 12.769, 9.06, 47, -8, 12.1),
    "B738-BDSF": (117.5, -1.685, .4261104, 11.6586, 7.54, 41, -9, 9.4),
}


def put(root, path, text):
    dest = root / path
    dest.parent.mkdir(parents=True, exist_ok=True)
    dest.write_bytes((text.strip() + "\n").encode("ascii"))


def model(root, name, profile):
    span, x, y, z, height, nose, main, track = profile
    dest = root / "SimObjects" / "Airplanes" / ("WingMan_" + name)
    put(dest, "aircraft.cfg", f"""
[VERSION]
major=1
minor=0
[GENERAL]
Category=airplane
atc_type="WINGMAN"
atc_model="WMJ"
icao_type_designator="ZZZZ"
icao_manufacturer="WingMan"
icao_model="{name}"
icao_engine_type="Jet"
icao_engine_count=2
icao_WTC="M"
[FLTSIM.0]
title="WingMan Jetway {name}"
model=""
texture=""
isUserSelectable=0
isAirTraffic=1
canBeUsedByAITraffic=0
isGeneric=0
atc_parking_types="GATE"
atc_id="WMJ"
ui_manufacturer="WingMan"
ui_type="{name}"
ui_variation="Jetway"
[SERVICES]
JETWAY=1
FUELTRUCK=0
BAGGAGE_LOADER=0
BAGGAGE_CART=0
CATERINGTRUCK=0
BOARDING_RAMP=0
GROUND_POWER_UNIT=0
PUSHBACK=0
MARSHALLER=0
""")
    # No geometry, textures, sounds or cockpit. Never substitute a visible type.
    put(dest, "model/model.cfg", "[models]\nnormal=WingMan.xml")
    guid = uuid.uuid5(uuid.NAMESPACE_URL, f"urn:wingman:jetway:{name}")
    put(dest, "model/WingMan.xml", f'<ModelInfo version="1.1" guid="{{{guid}}}"><LODS /></ModelInfo>')
    put(dest, "flight_model.cfg", f"""
[VERSION]
major=1
minor=0
[WEIGHT_AND_BALANCE]
max_gross_weight=180000
empty_weight=92000
reference_datum_position=0,0,0
empty_weight_CG_position=0,0,0
empty_weight_pitch_MOI=3300000
empty_weight_roll_MOI=1900000
empty_weight_yaw_MOI=4600000
[AIRPLANE_GEOMETRY]
wing_span={span}
wing_area=1330
wing_root_chord=19
wing_pos_apex_lon=7
wing_pos_apex_vert=-3
fuselage_length={146 if name.startswith('A321') else 129}
fuselage_diameter=13
[CONTACT_POINTS]
static_pitch=0
static_cg_height={height}
gear_system_type=1
max_number_of_points=3
point.0=1,{nose},0,{-height-.2},1500,0,1.5,60,0.2,2,0.8,0,0,0,250,280
point.1=1,{main},{-track},{-height-.2},1500,1,1.6,0,0.2,2,0.8,0,0,2,250,280
point.2=1,{main},{track},{-height-.2},1500,2,1.6,0,0.2,2,0.8,0,0,3,250,280
[INTERACTIVE POINTS]
number_of_interactive_points=1
interactive_point.0=0.4,{z/.3048:.6f},{x/.3048:.6f},{y/.3048:.6f},0,0,0,-90,0,0,0,0,0,0
[REFERENCE SPEEDS]
cruise_speed=440
flaps_up_stall_speed=135
full_flaps_stall_speed=115
""")
    put(dest,"engines.cfg","""[VERSION]
major=1
minor=0
[GENERALENGINEDATA]
engine_type=1
Engine.0=2,-18,-6
Engine.1=2,18,-6
[TURBINEENGINEDATA]
static_thrust=26000""")
    put(dest,"systems.cfg","[VERSION]\nmajor=1\nminor=0\n[LIGHTS]")
    put(dest,"ai.cfg","[VERSION]\nmajor=1\nminor=0\n[TAKEOFF]\ntakeoffVerticalSpeedGround=0")


def build():
    output = ROOT / "artifacts" / (PACKAGE + ".zip")
    output.parent.mkdir(exist_ok=True)
    with TemporaryDirectory() as work:
        root = Path(work) / PACKAGE
        for name, profile in PROFILES.items():
            model(root, name, profile)
        entries = []
        for folder in sorted((root / "SimObjects/Airplanes").iterdir()):
            for p in [*folder.glob("*.cfg"), *folder.glob("model/*")]:
                entries.append({"path": p.relative_to(root).as_posix(), "size": p.stat().st_size,
                                "date": 134266464000000000})
        put(root,"layout.json", json.dumps({"content":entries},indent=2))
        put(root,"manifest.json", json.dumps({
            "dependencies":[], "content_type":"AIRCRAFT","title":"WingMan Jetway Lab",
            "manufacturer":"WingMan","creator":"WingMan","package_version":"0.1.0",
            "minimum_game_version":"1.0.0","release_notes":{"neutral":{"LastUpdate":"","OlderHistory":""}}
        },indent=2))
        with ZipFile(output,"w",compression=ZIP_DEFLATED) as z:
            for path in ["layout.json","manifest.json"]+[v["path"] for v in entries]:
                z.writestr(PACKAGE+"/"+path,(root/path).read_bytes())
        with ZipFile(output) as z:
            assert z.testzip() is None
            for v in entries:
                assert len(z.read(PACKAGE+"/"+v["path"]))==v["size"]
            for name, (_,x,y,front,*_) in PROFILES.items():
                base=PACKAGE+"/SimObjects/Airplanes/WingMan_"+name+"/"
                xml=ET.fromstring(z.read(base+"model/WingMan.xml"))
                assert xml.find("LODS") is not None and not xml.findall(".//LOD")
                cfg=z.read(base+"aircraft.cfg").decode("ascii")
                assert "isUserSelectable=0" in cfg and "canBeUsedByAITraffic=0" in cfg
                fm=z.read(base+"flight_model.cfg").decode("ascii")
                point=fm.split("interactive_point.0=")[1].splitlines()[0].split(",")
                assert len(point)==14 and point[4]=="0"
                assert all(abs(float(a)*.3048-b)<.00001 for a,b in zip(point[1:4],(front,x,y)))
        print(output,output.stat().st_size,"bytes, checked",len(entries),"files")


if __name__=="__main__":
    build()
