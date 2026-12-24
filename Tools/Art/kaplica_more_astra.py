"""Kaplica 28–37. Run with Blender -b --factory-startup -P this_file."""
import sys
from pathlib import Path
from math import sin, cos, tau, pi

import bpy
from mathutils import Vector, Matrix

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
from kaplica_props import Part, flat, THEME, OUTPUT, material, report, solidity, export
from kaplica_buildings import rect

T, D, S, K = "timber", "timber_dark", "stone", "stone_dark"
C, N, M = "cloth", "snow", "metal"
SIGNS = (-1, 1)


def span(x, r):
    return x-r, x+r


def block(p, x, y, z, w, d, h, mat=T, b=.014, j=.003):
    p.box(span(x, w/2), span(y, d/2), (z, z+h), mat, b, j)


def log(p, a, b, r, n=10):
    v = (Vector(b)-Vector(a)).normalized()
    p.cone(a, b, r, r*.97, n, D)
    for c, sign in ((Vector(a), -1), (Vector(b), 1)):
        p.cone(c-v*sign*.01, c+v*sign*.008, r*.86, r*.84, n, T)


def sack(p, x, y, z, w, d, h):
    # Pinched corners and a cord tightened across the middle.
    pts = []
    for t, scale in [(0,.8), (.23,1), (.68,.96), (.9,.74), (1,.34)]:
        for i in range(10):
            a = tau*i/10
            pts.append((x+w*.5*scale*cos(a)+p.j(.025),
                        y+d*.5*scale*sin(a)+p.j(.024), z+h*t))
    p.hull(pts, C)
    p.sweep([(x,y+d*u,z+h*v) for u,v in
             [(-.38,.03),(-.49,.25),(-.47,.68),(-.36,.91),(-.16,1.01),
              (.16,1.01),(.36,.91),(.47,.68),(.49,.25),(.38,.03)]], .045,.04,D)
    if d < .3:
        return
    p.cone((x+w*.32,y,z+h*.8),(x+w*.46,y,z+h),.055,.1,6,C)
    p.mound(flat(z+h*.92), x-.08,y,w*.34,d*.31,.15)


def tezgah(p):
    block(p,0,0,0,3.79,2.78,1.04,D)
    for s in SIGNS:
        for i in range(12):
            block(p,(i-5.5)*.31,1.396*s,.06,.299,.06,.95,T,.006)
        for i in range(9):
            block(p,1.897*s,(i-4)*.30,.06,.06,.29,.95,T,.006)
        block(p,0,1.43*s,.06,3.86,.07,.13)
        block(p,1.93*s,0,.06,.07,2.8,.13)
        for t in SIGNS:
            block(p,1.82*s,1.32*t,0,.23,.23,2.59,D,.025)
        block(p,0,s*1.26,2.38,3.86,.15,.19)
    for i in range(7):
        block(p,0,(i-3)*.42,1,3.98,.418,.15,T,.021)
    for x,y in [(-1.25,-.92),(-.41,-.92),(1.24,-.92),(1.24,-.14),
                (1.24,.64),(-1.25,.77)]:
        block(p,x,y,1.14,.76,.65,.11,D,0)
        for s in SIGNS:
            block(p,x+s*.36,y,1.15,.055,.66,.27,T,0)
            block(p,x,y+s*.3,1.15,.69,.06,.27,T,0)
        for i in range(3):
            for k in SIGNS:
                p.rock((x+.21*(i-1),y+k*.115,1.24),.13,.13,.22+p.j(.05),
                       p.r.choice([T,D,C]),5,((0,.65),(.52,1),(1,.46)))
    p.mound(flat(1.15),.44,-1.15,.51,.29,.11)
    p.mound(flat(1.15),-1.57,.1,.38,.63,.15)
    for s in SIGNS:
        def slope(x,y,z):
            return Vector((x,s*y,3.2-.42*y+z))
        for i in range(11):
            mat = D if i%2==0 else "towel"
            x = (i-5)*.39
            p.box(span(x,.196),(-.01,1.58),(-.1,0),mat,0,0,f=slope)
            block(p,x,s*1.55,2.23,.392,.09,.32,mat,0,0)
        p.snow(slope,(-2.13,2.13),(-.03,.65),.22,.32,ragged=.13)
        for x,y in [(-1.73,1.26),(1.6,1.45),(.35,.75)]:
            p.mound(slope,x,y,.46,.26,.14)
        for x in [-1.85,-1.74,1.63]:
            p.icicle((x,1.59*s,2.56),.26+p.j(.09))


def odun_kesme(p):
    p.snow(flat(.035),(-1.96,1.96),(-1.96,1.96),.16,.45,drip=.04)
    block(p,0,0,0,3.91,3.91,.09,N,.04)
    for i in range(7):
        for k in range(4):
            x = (i-3)*.51
            log(p,(x,.13+p.j(.09),.39+k*.49),(x,1.85,.39+k*.49),.258)
    for s in SIGNS:
        for y in (.3,1.62):
            p.sweep([(s*1.88,y,.07),(s*1.83,y,2.19)],.15,.18,T)
        p.sweep([(s*1.86,y,z) for y,z in [(-.66,.1),(.42,1.8)]],.14,.16,T)
    p.snow(flat(2.07),(-1.81,1.81),(.12,1.91),.32,.34,ragged=.1)
    for x in (-1.56,-.39):
        for s in SIGNS:
            p.sweep([(x,-1+s*.53,.09),(x,-1-s*.24,1.34)],.15,.15,T)
    for s in SIGNS:
        block(p,-.99,-1+s*.33,.36,1.68,.1,.12,D)
    block(p,-.99,-1,.86,1.74,.29,.17)
    log(p,(-1.77,-1,1.21),(-.15,-1,1.21),.22)
    p.mound(flat(1.39),-1.21,-1,.53,.19,.1)
    log(p,(.89,-.93,.07),(.89,-.93,.82),.52,13)
    p.mound(flat(.82),1.16,-.88,.24,.36,.11)
    p.sweep([(.81,-.94,.95),(1.61,-.85,1.61)],.086,.08,T)
    p.box((.61,.98),(-1,-.88),(.78,1.11),M,.016,0,(.56,1.3),(.08,0))
    for i in range(3):
        log(p,(.32+i*.32,-1.85,.24),(.18+i*.34,-1.47,.23),.104,7)


def kizak_parki(p):
    for i in range(4):
        x = (i-1.5)*1.49
        y = p.j(.08)
        for s in SIGNS:
            p.sweep([(x+s*.59,y+u,z) for u,z in
                     [(1.84,.095),(-1.32,.095),(-1.59,.18),(-1.78,.37),(-1.86,.56)]],
                    .14,.19,D)
            for v in [-1.23,.09,1.46]:
                block(p,x+s*.65,y+v,.14,.108,.13,.65,T,0)
            block(p,x,y+s*1.24,.16,1.36,.16,.12,D)
        for k in range(5):
            block(p,x+(k-2)*.24,y+.19,.26,.235,3.12,.11,T,0)
        for k in range(3):
            if k == 0 and i in (0,2):
                cy = y-.98
                log(p,(x-.51,cy,.69),(x+.51,cy,.69),.34,12)
                for s in SIGNS:
                    m = Matrix.Translation((x+s*.36,cy,.69)) @ Matrix.Rotation(pi/2,4,'Y')
                    p.lathe(rect(.32,.357,-.05,.05),12,K,m)
                p.mound(flat(.986),x,cy,.39,.213,.104)
            else:
                sack(p,x,y-1+k*1.01,.36,1.24,1.11,.64+p.j(.11))
        p.mound(flat(.37),x,y+1.59,.55,.15,.09)
        block(p,x,y+1.5,.73,1.41,.11,.12)


def kaynak_aniti(p):
    p.cone((0,0,0),(0,0,.16),1.39,1.39,12,K)
    p.cone((0,0,.14),(0,0,.238),1.22,1.22,12,"water")
    for n,r,R,z,h in [(12,1.14,1.5,0,.36),(8,.34,.72,.22,.36)]:
        for i in range(n):
            a = tau*i/n
            H = h+p.j(.027)
            p.hexa([(u*cos(v),u*sin(v),w) for w in (z,z+H)
                    for u,v in rect(r,R,a+.004,a+tau/n-.004)],S,.023)
            if i%3:
                m = (R+r)/2
                p.mound(flat(z+H),m*cos(a+pi/n),m*sin(a+pi/n),.19,.16,.083)
    # Skewed fracture planes in the shaft.
    rings = []
    for z,r,tilt in [(.21,.57,0),(1.34,.55,.21),(2.23,.51,-.26),(3.18,.44,.1)]:
        rings.append([(r*cos(a),r*sin(a),z+tilt*cos(a)+p.j(.08))
                      for a in [tau*i/7+.17 for i in range(7)]])
    for lo,hi in zip(rings,rings[1:]):
        p.add(lo+hi,[tuple(range(7)),tuple(range(7,14))]+
              [(i,(i+1)%7,(i+1)%7+7,i+7) for i in range(7)],S,.024)
    for ring in rings[1:3]:
        for j in range(7):
            a,b = [Vector(ring[k%7]) for k in (j,j+1)]
            for v in (a,b):
                v.x *= 1.006
                v.y *= 1.006
            mid = (a+b)/2 + Vector((0,0,p.j(.11)))
            p.hull([a,b,mid,mid+Vector((0,0,-.045)),mid*.992],K)
    p.hull([(x*s,y*s,z+h) for x,y,z in rings[-1]
            for s,h in [(1,-.14),(1.05,.045),(.63,.135)]]+[(0,0,3.4)],N)


def havlu_ipi(p):
    for s in SIGNS:
        x = s*1.83
        # A short return towel draped over each end crossbar.
        block(p,x,0,1.49,.156,.984,.129,T)
        for j in range(7):
            block(p,x+s*(.082+.024*cos(j*2)),(j-3)*.13,0,.086,.142,1.647,"towel",.015,0)
        block(p,x,0,1.56,.264,.933,.099,"towel",.026,0)
        block(p,x,0,0,.24,.26,1.72,D,.026)
        p.mound(flat(1.72),x,0,.155,.16,.08)
        p.mound(flat(0),x,0,.17,.45,.134)
    def line(x):
        return 1.49+.044*x*x
    p.sweep([(x,0,line(x)) for x in [-1.98,-1.22,0,1.22,1.98]],.084,.089,T)
    for i in range(3):
        cx = (i-1)*1.15
        for s in SIGNS:
            pts = []
            for k in range(13):
                u = k/12-.5
                x = cx+1.145*u
                fold = .053*sin(k*1.68+i)
                for v,h in [(0,-.002),(.09,.092),(.82,1.27),(1,line(x)),(1.02,line(x)+.076)]:
                    pts.append((x,s*(.112+fold*(1.15-v*.66) if v<1 else .09 if v==1 else .04)
                                +(.029 if i==1 else 0),h+.024*sin(k*.8+i)*(1-v) if v>0 else h))
            # Close each pleated face against the lining.
            for j in range(4):
                strip = [pts[a+b] for a in range(j,61+j,5) for b in (0,1)]
                verts = strip + [(x,0,z) for x,y,z in strip]
                faces = [(a,a+2,a+3,a+1) for a in range(0,24,2)]
                faces += [tuple(k+26 for k in f) for f in faces]
                edge = list(range(0,26,2))+list(range(25,0,-2))
                faces += [(a,b,b+26,a+26) for a,b in zip(edge,edge[1:]+edge[:1])]
                p.add(verts,faces,C if j==0 else "towel")
    # Close the folded top and give each towel a continuous lining.
    block(p,0,0,0,3.48,.048,1.49,"towel",.006,0)
    for x in (-.575,.575):
        block(p,x,0,0,.038,.226,line(x)+.047,C,.008,0)


def fici_dizisi(p):
    for i in range(5):
        x = (i-2)*.768
        z = .564
        m = Matrix.Translation((x,0,z)) @ Matrix.Rotation(pi/2,4,'X')
        p.lathe([(.32,-.43),(.36,-.43),(.409,-.19),(.418,.13),(.36,.43),(.32,.43)],14,T,m)
        p.cone((x,-.406,z),(x,.406,z),.347,.347,14,D)
        for s in SIGNS:
            for u,r in [(.39,.386),(.22,.421)]:
                p.lathe([(r+dr,s*u+dy) for dr,dy in rect(-.034,.003,-.031,.031)],14,K,m)
            for k in range(-2,3):
                a = k*.13
                p.hull([(x+v,s*y,z+t*(.326**2-v*v)**.5)
                        for v in span(a,.062) for t in SIGNS for y in (.4,.417)],T)
            block(p,x+s*.235,0,0,.185,.84,.275,D,.025)
        p.mound(flat(.898),x,0,.366,.414,.214+p.j(.02))
    block(p,0,0,0,3.88,.6,.21,D)
    block(p,0,0,.15,3.89,.12,.855,D)
    for x in (-1.946,1.946):
        block(p,x,0,0,.099,.92,1.008,D)
        p.mound(flat(.998),x,0,.05,.46,.09)


def tezgah_sirasi(p):
    for i in range(4):
        x = i-1.5
        outer = i in (0,3)
        block(p,x,0,0,.996,.91 if outer else .55,1.013,D,.008,0)
        if outer:
            for k in range(5):
                block(p,x+(.488 if x>0 else -.488),(k-2)*.172,.106,.024,.167,.78,T,0,0)
            for z in (.01,.87):
                block(p,x+(.48 if x>0 else -.48),0,z,.04,.89,.135,T,.008,0)
        for s in SIGNS:
            for k in range(5 if outer else 0):
                block(p,x+.168*(k-2),s*.46,.09,.164,.035,.82,T,0)
            for z in (.012,.867):
                block(p,x,s*.452,z,.99,.094,.133,T,.012,0)
            for t in SIGNS:
                block(p,x+t*.424,s*.45,0,.13,.1,1.018,T,.012,0)
                for z in (.078,.934):
                    p.cone((x+t*.424,s*.49,z),(x+t*.424,s*.5,z),.028,.025,6,K)
            if i in (0,3):
                p.sweep([(x+t*.37,s*.475,.5+t*.365) for t in SIGNS],.046,.119,T,.007,0)
            else:
                for z in (.13,.5):
                    sack(p,x,s*.349,z,.919,.25,.36)
                block(p,x,s*.47,.456,.848,.059,.071,D,.009,0)
        p.snow(flat(1.002),span(x,.465),(-.44,.44),.13,.21,ragged=.078)
    block(p,0,0,0,3.96,.47,1.004,D,.006,0)


def devrik_kizak(p):
    # Two sleds on their sides, runners facing outward.
    for s in SIGNS:
        x = s*.99
        block(p,x,0,0,1.98,.142,1.01,D,.008,0)
        for k in range(6):
            block(p,x,0,k*.168,1.96,.19,.163,T,.011,0)
        for t in SIGNS:
            for a in (-.69,.52):
                block(p,x+a*s,t*.244,.033,.128,.346,.965,D)
            for z in (.093,.918):
                p.sweep([(x+s*u,t*v,z) for u,v in
                         [(-.98,.4),(.52,.4),(.72,.35),(.86,.23),(.94,.063)]],.125,.145,T)
            p.sweep([(x-s*.69,t*.39,.15),(x+s*.54,t*.39,.88)],.1,.101,T)
            p.mound(flat(.98),x-.14*s,t*.386,.56,.103,.093)
        p.snow(flat(.994),span(x,.91),(-.12,.12),.12,.18,drip=.156,ragged=.04)
        block(p,x-.69*s,0,0,.102,.912,1.012,D)
    block(p,0,0,0,.095,.24,1.023,D)


def buhar_borusu(p):
    m = Matrix.Rotation(pi/2,4,'Y')
    m.translation = (0,0,.566)
    p.lathe([(.361,-1.98),(.43,-1.98),(.43,1.98),(.361,1.98)],16,M,m)
    for x in (-1.91,-.67,.67,1.91):
        p.lathe([(r,x+u) for r,u in [(.418,-.07),(.458,-.07),(.47,-.052),
                 (.47,.052),(.458,.07),(.418,.07)]],16,K,m)
    for x in (-1.56,-.53,.53,1.56):
        p.box(span(x,.285),(-.49,.49),(0,.32),S,.035,.006,(.84,.79))
    block(p,0,0,0,3.96,.45,.194,K)
    p.cone((-1.7,0,.566),(1.7,0,.566),.381,.381,16,K)
    # Square cast flange with chamfered corners and four studs.
    block(p,0,0,0,.17,.954,1.041,K,.04,0)
    for y in (-.382,.382):
        for z in (.136,.915):
            p.cone((-.126,y,z),(.126,y,z),.049,.049,6,M)
    p.mound(flat(1.03),0,0,.116,.451,.111)
    def curve(x,y,h):
        return Vector((x,y,.566+(.43**2-y*y)**.5+h))
    p.snow(curve,(-1.9,1.92),(-.184,.191),.139,.22,ragged=.1,drip=.05)
    for x in (-.95,.98):
        p.mound(curve,x,0,.55,.27,.145)


def kutuk_istifi(p):
    for k in range(3):
        for i in range(12):
            x = (i-5.5)*.332
            log(p,(x,-.46+p.j(.027),.17+.326*k),
                (x,.455+p.j(.024),.17+.326*k),.166+p.j(.009),9)
    block(p,0,0,0,3.942,.53,1.005,D,.01,0)
    for x in (-1.66,1.66):
        block(p,x,0,0,.13,.98,1.016,D)
        p.mound(flat(1),x,0,.131,.468,.091)
    p.snow(flat(.966),(-1.83,1.86),(-.45,.45),.175,.215,ragged=.086)


PARTS = [(tezgah,4,3,1),(odun_kesme,4,4,0),(kizak_parki,6,4,0),(kaynak_aniti,3,3,0),
         (havlu_ipi,4,1,1.45),(fici_dizisi,4,1,1),(tezgah_sirasi,4,1,1),
         (devrik_kizak,4,1,1),(buhar_borusu,4,1,1),(kutuk_istifi,4,1,1)]


def preview(models, draft):
    scene = bpy.context.scene
    scene.render.engine = 'CYCLES'
    scene.cycles.samples = 3 if draft else 24
    scene.cycles.use_denoising = True
    scene.render.resolution_x, scene.render.resolution_y = 1600, 2700
    scene.render.resolution_percentage = 50 if draft else 100
    scene.view_settings.exposure = -.72
    scene.view_settings.view_transform = 'Standard'
    world = bpy.data.worlds.new('Sky')
    world.use_nodes = True
    world.node_tree.nodes['Background'].inputs[0].default_value = (.54,.61,.75,1)
    scene.world = world
    bpy.ops.object.light_add(type='SUN')
    sun = bpy.context.object
    sun.rotation_euler = Vector((.45,.5,-1)).to_track_quat('-Z','Y').to_euler()
    sun.data.energy = 2.35
    sun.data.angle = .14
    bpy.ops.mesh.primitive_plane_add(size=200,location=(0,0,-.004))
    ground = bpy.data.materials.new('Studio')
    ground.diffuse_color = (.48,.5,.55,1)
    bpy.context.object.data.materials.append(ground)
    turn = Vector((.62,-1,.81)).to_track_quat('Z','Y')
    bpy.ops.object.camera_add(location=turn @ Vector((0,0,50)),rotation=turn.to_euler())
    cam = scene.camera = bpy.context.object
    cam.data.type = 'ORTHO'
    cam.data.ortho_scale = 27
    for i,obj in enumerate(models):
        pts = [turn.inverted() @ v.co for v in obj.data.vertices]
        lo,hi = [Vector(fn(q[a] for q in pts) for a in range(3)) for fn in (min,max)]
        scale = min(6.85/(hi.x-lo.x),4.35/(hi.y-lo.y))
        obj.scale = (scale,)*3
        x,y = (i%2-.5)*8, (2-i//2)*5.4
        pos = turn @ (Vector((x,y+.19,0))-(lo+hi)*(.5*scale))
        obj.location = pos - (turn @ Vector((0,0,1)))*(pos.z/cam.matrix_local.to_3x3()[2][2])
        bpy.ops.object.text_add(location=turn @ Vector((x,y-2.35,32)),rotation=turn.to_euler())
        label = bpy.context.object
        label.data.body = f'{28+i}   {obj.name}'
        label.data.align_x = 'CENTER'
        label.data.size = .34
        label.data.materials.append(material(K))
        label.visible_shadow = False
    scene.render.filepath = str(THEME/'more_astra.png')
    bpy.ops.render.render(write_still=True)


def main():
    draft = '--draft' in sys.argv
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.scene.unit_settings.system = "METRIC"
    models = []
    for build,w,d,h in PARTS:
        key = build.__name__
        p = Part(key)
        build(p)
        obj = p.finish(w,d)
        bpy.context.view_layer.update()
        report(key,[obj],w,d,h)
        assert len(obj.data.loop_triangles) < 6000 and obj.data.uv_layers.active
        if h:
            assert min(solidity(obj,w,d,h)) == 100, key
            if build not in (havlu_ipi, tezgah):
                assert 1 <= obj.dimensions.z <= 1.15, key
            elif build == havlu_ipi:
                assert abs(obj.dimensions.z-1.8) < .001
        models.append(obj)
    print('Door checks N/A (no buildings)')
    if not draft:
        OUTPUT.mkdir(parents=True, exist_ok=True)
        for obj in models:
            export(obj.name,[obj])
    preview(models,draft)


if __name__ == '__main__':
    main()

