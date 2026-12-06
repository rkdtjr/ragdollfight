"""
영상 속 두 선수 (청록 teal / 주황 orange)를 색으로 추적해 상대 움직임 지표 출력. 참고 영상과 우리 영상에 같은 방법을 적용해 비교용.
사용: uv run --no-project --with numpy python tools/proto/track_pair.py <영상> <시작 s> <길이 s> <teal x> <teal y> <orange x> <orange y>
  시작 위치는 640x360으로 줄인 화면 기준 픽셀. 이후 직전 위치 반경 45 px 안에서만 찾음 (배경의 비슷한 색 제외)
출력: 추적 실패 프레임 수, 거리/몸 크기 (평균·표준편차), 거리 변화 속도, 두 선수 축 회전 속도 (°/s)
  몸 크기 = 마스크 면적의 제곱근 → 옷·머리색이 다른 참고 영상과는 거리 절댓값 비교 불가. 축 회전 속도·거리 변동 비율만 비교
"""
import numpy as np, subprocess, sys
vid,ss,dur=sys.argv[1],sys.argv[2],sys.argv[3]
pos=[np.array([float(sys.argv[4]),float(sys.argv[5])]),np.array([float(sys.argv[6]),float(sys.argv[7])])]
W,H=640,360; R=45
p=subprocess.run(['ffmpeg','-loglevel','error','-ss',ss,'-t',dur,'-i',vid,'-vf',f'fps=30,scale={W}:{H}','-f','rawvideo','-pix_fmt','rgb24','-'],capture_output=True)
fr=np.frombuffer(p.stdout,np.uint8).reshape(-1,H,W,3).astype(int)
yy,xx=np.mgrid[0:H,0:W]
rows=[]
for i,im in enumerate(fr):
    r,g,b=im[...,0],im[...,1],im[...,2]
    masks=[(g>120)&(b>110)&(r<140)&(g-r>45), (r>180)&(g>70)&(g<190)&(b<110)&(r-b>100)]
    row=[]
    for k,m in enumerate(masks):
        win=m&((xx-pos[k][0])**2+(yy-pos[k][1])**2<R*R)
        ys,xs=np.nonzero(win)
        if len(xs)>=15:
            pos[k]=np.array([xs.mean(),ys.mean()])
            row.append((xs.mean(),ys.mean(),len(xs)))
        else: row.append(None)
    rows.append(row)
# 지표: 거리/몸크기, 쌍 축 각속도, 중점 기준 각자 속도
d=[];ang=[];sz=[];rel=[]
for row in rows:
    if None in row: d.append(np.nan);ang.append(np.nan);continue
    a,b=np.array(row[0][:2]),np.array(row[1][:2])
    s=np.sqrt((row[0][2]+row[1][2])/2); sz.append(s)
    d.append(np.linalg.norm(a-b)/s); ang.append(np.arctan2(*(b-a)[::-1]))
d=np.array(d); ang=np.unwrap(np.nan_to_num(np.array(ang)))
dd=np.abs(np.diff(d))*30; da=np.abs(np.diff(ang))*30*180/np.pi
ok=~np.isnan(dd)
print(f"frames {len(rows)} lost {sum(1 for r in rows if None in r)} | dist/size mean {np.nanmean(d):.2f} sd {np.nanstd(d):.2f} min {np.nanmin(d):.2f} max {np.nanmax(d):.2f} | |d dist|/s {np.nanmean(dd):.2f} | axis rot deg/s mean {np.nanmean(da[ok]):.0f} p90 {np.nanpercentile(da[ok],90):.0f}")
print("dist/size @0.2s:", ' '.join(f"{x:.1f}" for x in d[::6]))
