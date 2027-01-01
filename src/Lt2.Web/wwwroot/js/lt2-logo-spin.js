/*
 * The turning logo. It runs under the site's Content Security Policy, which allows no inline styles (design 6.4), so:
 *   1. the shadow root's styles are a constructed stylesheet (adoptedStyleSheets) instead of a <style> element;
 *   2. the flat SVG paths get a class instead of a style="" attribute; the colours come from that stylesheet.
 *   3. the distance fields are computed a few rows at a time before the element is defined (computeFields), so they never
 *      hold up a tap or a scroll; until then the page shows the still logo inside the element (TurningLogo.razor).
 * js/lt2-logo.js loads this file, only where the logo stands and turns.
 */
/*!
 * <lt2-logo-spin> – the Lietuva 2.0 logo turning in 3D.
 *
 * Seen from the front the object is the flat logo; turned edge-on, its
 * outline is a person: a politician at a rostrum on one edge, a parent
 * lifting a child on the other. The roles swap on every full turn: first the
 * man speaks and the woman lifts the child, then the woman speaks and the
 * man lifts the child.
 *
 * Usage:
 *   <script src="lt2-logo-spin.js" defer></script>
 *   <lt2-logo-spin style="width:240px"></lt2-logo-spin>
 *
 * Attributes (all optional):
 *   motion       "spin" (default) – full turns: logo → politician → parent →
 *                logo, then the same with the roles swapped;
 *                "swing" – turns to one edge and back, then to the other,
 *                so the logo is never seen from behind (the man speaks, the
 *                man lifts the child).
 *   period       seconds per loop (default 14.4 for spin, which is two full
 *                turns; 8.8 for swing).
 *   angle        fixed angle in degrees; disables the animation.
 *   perspective  camera distance in logo units (default 0 = orthographic).
 *   label        accessible name (default "Lietuva 2.0 logotipas").
 *
 * Colours: the CSS custom properties --lt2-slate, --lt2-leaf and --lt2-brand
 * (on the element or any ancestor) override the logo's three colours, e.g.
 *   lt2-logo-spin { --lt2-slate: var(--slate); --lt2-leaf: var(--leaf); --lt2-brand: var(--brand); }
 * The logo redraws when the page's colour scheme or theme attribute changes.
 *
 * The element is sized by CSS (default width 200px, aspect ratio of the
 * logo). It pauses while off-screen, shows the still logo when the reader
 * prefers reduced motion, and falls back to a flat SVG without WebGL 2.
 *
 * How it works: the solid is the intersection of the logo extruded along
 * the depth axis and a person extruded along the width axis, so
 * the front view is the logo and the side view is the person. The front and
 * back faces are drawn in the flat logo colours without shading, so from the
 * front it reads as the 2D logo; the side walls are a darker tone, and the
 * thickness shows as it turns. Both sides of one solid would show the same
 * outline, so the person changes at the exact back and the exact front,
 * where the depth cannot be seen.
 * The shape is ray-marched in a fragment shader over signed distance fields
 * computed once, here, from the logo polygons and the figure outlines.
 * A frame is drawn twice: one ray through the middle of every pixel, then 8
 * rays in the pixels where that picture changes, so the edges, the inner ones
 * too, are smooth on a screen with large pixels. While the logo stands still
 * between two moves, nothing is drawn.
 *
 * The figures' colours come from the logo: edge-on, each row shows the
 * colour of the logo piece that reaches furthest to that side. So the
 * colours come in fixed bands, and the figures put their natural colour
 * changes on them:
 *   left edge (90°, politician): grey to y 321 (the rostrum's desk), dark
 *                             green below (its foot);
 *   right edge (270°, parent): grey to y 125 (the child; the parent's hands
 *                             end there), light green to y 373 (the hem of
 *                             the dress or shorts), dark green below.
 * Each figure also covers every row the logo covers (y 53–511), or the
 * front view would get a slit.
 *
 * The outlines are drawn from silhouettes on openclipart.org (public domain,
 * CC0): 221888, 310702, 260578, 245208, 257199.
 */
(function () {
  'use strict';
  if (typeof window === 'undefined' || !window.customElements || customElements.get('lt2-logo-spin')) return;

  // Logo polygons in the SVG's user units (viewBox 28 44 604 474), drawn
  // with a 10-unit round-joined stroke of the same colour.
  // Each piece's colour can be set with a CSS custom property on the element
  // or any ancestor (--lt2-slate, --lt2-leaf, --lt2-brand), e.g. to follow a
  // page's dark theme; the colour here is the default.
  var LOGO = [
    { name: 'slate', color: '#a7b1ac', pts: [70, 78, 345, 106, 352, 58, 396, 108, 292, 112, 293, 240, 168, 243, 165, 316, 40, 298] },
    { name: 'leaf', color: '#7cc242', pts: [318, 142, 556, 130, 558, 190, 618, 192, 566, 256, 570, 352, 330, 368] },
    { name: 'brand', color: '#1f6b3a', pts: [200, 265, 292, 270, 300, 396, 478, 390, 532, 466, 476, 470, 474, 506, 186, 490] }
  ];
  var STROKE = 5;          // half the stroke width
  var CENTER = [330, 281]; // centre of the logo's bounding box
  // Distance-field textures: origin and size in logo units, one texel per unit.
  var LOGO_TEX = { x: 20, y: 36, w: 620, h: 490 };
  var FIG_TEX = { x: -108, y: 36, w: 216, h: 490 }; // x here is depth (z)
  var BOX = [300, 235, 102]; // half extents of the solid, centred

  // Signed distance to a polygon (flat x, y list), negative inside.
  function sdPoly(px, py, v) {
    var n = v.length / 2, d = Infinity, s = 1;
    for (var i = 0, j = n - 1; i < n; j = i, i++) {
      var ix = v[2 * i], iy = v[2 * i + 1], jx = v[2 * j], jy = v[2 * j + 1];
      var ex = jx - ix, ey = jy - iy, wx = px - ix, wy = py - iy;
      var t = Math.max(0, Math.min(1, (wx * ex + wy * ey) / (ex * ex + ey * ey)));
      var bx = wx - ex * t, by = wy - ey * t;
      d = Math.min(d, bx * bx + by * by);
      var c1 = py >= iy, c2 = py < jy, c3 = ex * wy > ey * wx;
      if ((c1 && c2 && c3) || (!c1 && !c2 && !c3)) s = -s;
    }
    return s * Math.sqrt(d);
  }
  // ---- Figure outlines ----
  // Each figure is its outer outline and the openings in it, as flat lists of
  // (depth z, logo y). The parents are listed as the solid holds them, which
  // is mirrored on screen: the right edge is seen from the other side.
  var MAN_SPEAKING = [
    [-3.4,53.4,-7.1,54.4,-10.9,56.4,-14.1,59.6,-15.9,62.1,-17.6,66.4,-18.6,71.9,-18.6,77.1,-18.1,79.4,-18.6,80.4,
      -20.9,80.9,-21.6,81.6,-22.1,83.4,-21.9,87.6,-21.4,89.6,-20.1,92.1,-18.4,93.9,-16.6,94.6,-15.6,95.6,-13.1,102.9,
      -12.9,106.9,-14.1,116.1,-14.9,116.9,-17.6,118.1,-22.4,122.9,-24.4,124.1,-32.9,126.9,-39.1,128.1,-50.1,131.4,
      -54.1,133.1,-55.4,134.6,-56.6,139.6,-59.6,155.6,-62.4,164.1,-65.9,173.1,-67.4,179.4,-67.4,188.9,-66.6,196.4,
      -66.6,203.1,-67.9,207.9,-67.9,236.9,-68.4,237.4,-90.6,237.4,-90.9,237.6,-90.9,255.6,-90.6,255.9,-87.4,255.9,
      -86.6,256.9,-85.9,260.1,-85.9,261.9,-83.1,272.1,-82.9,274.9,-80.1,285.1,-80.1,286.9,-77.6,296.1,-76.1,304.1,
      -74.4,310.1,-74.1,312.9,-72.9,318.1,-72.4,318.6,-60.1,318.6,-58.1,319.4,-50.1,319.4,-49.6,319.9,-49.6,510.9,
      -49.4,511.1,47.9,511.1,48.1,510.9,48.1,319.9,48.6,319.4,56.4,319.4,58.1,318.6,69.9,318.6,70.4,318.1,71.1,315.4,
      71.1,314.1,74.9,300.9,74.9,299.9,76.4,295.6,78.4,286.9,79.9,282.6,80.1,280.1,81.4,276.6,81.4,275.6,83.1,270.4,
      83.1,268.9,85.9,259.9,86.1,257.4,87.1,255.9,90.4,255.9,90.6,255.6,90.6,237.9,90.1,237.4,83.6,237.4,83.1,236.9,
      84.6,229.4,85.6,220.6,85.6,210.1,84.6,202.9,83.4,198.1,81.6,193.9,81.4,189.9,80.6,188.6,77.4,185.6,71.9,181.1,
      68.9,179.6,66.4,179.9,64.6,181.1,63.6,183.4,63.6,184.9,64.1,186.4,66.1,188.4,75.9,193.9,77.4,195.1,78.9,198.1,
      80.4,203.4,81.1,208.6,81.4,215.4,81.1,215.6,81.1,220.9,80.6,225.6,78.6,236.6,77.9,237.4,76.9,237.4,75.9,236.4,
      73.9,236.4,73.1,237.4,56.6,237.4,56.1,236.9,56.1,225.6,56.6,224.1,56.6,213.4,56.9,213.1,56.6,174.1,56.1,172.6,
      55.6,162.6,54.9,159.1,54.6,154.9,53.4,148.9,53.1,145.6,51.9,141.4,49.9,138.4,47.9,136.4,44.1,133.9,35.1,130.4,
      33.4,130.1,28.9,128.6,20.9,125.4,19.1,123.9,17.9,122.1,16.6,121.6,16.1,121.9,15.6,123.1,15.4,125.9,13.1,134.6,
      9.1,144.6,7.6,149.9,6.6,151.1,6.1,151.1,4.6,149.6,3.4,146.6,3.4,145.4,4.9,143.1,5.1,141.1,2.1,136.6,1.6,134.9,
      8.4,127.6,11.9,122.6,13.9,118.9,14.1,117.4,12.9,112.6,12.9,106.1,14.6,95.9,15.9,94.6,18.4,93.6,20.4,91.6,21.9,
      86.6,21.9,82.6,21.4,81.6,19.6,80.4,18.6,79.1,18.6,76.6,19.1,75.1,19.1,71.6,18.4,67.6,17.4,64.6,14.4,59.6,11.4,
      56.9,6.4,54.1,0.9,53.1],
    [-14.1,119.1,-13.1,119.6,-9.9,124.9,-4.4,130.6,-2.6,133.4,-2.9,134.9,-7.1,140.9,-7.1,142.4,-5.1,144.4,-4.9,145.4,
      -8.4,152.4,-8.6,160.1,-9.1,160.9,-9.6,160.6,-10.1,158.9,-10.4,155.4,-11.4,150.1,-11.6,143.6,-12.6,140.6,-12.9,
      137.9,-14.4,130.6,-15.1,120.9]
  ];
  var WOMAN_SPEAKING = [
    [-1.9,53.1,-7.4,54.6,-10.4,56.1,-13.1,58.1,-15.6,60.6,-17.9,63.6,-20.6,69.9,-21.1,72.6,-21.1,75.4,-23.4,89.4,
      -23.4,91.6,-24.4,99.1,-24.4,103.9,-24.6,104.1,-24.6,107.4,-24.1,109.4,-22.9,111.9,-20.9,113.9,-15.9,115.4,-11.4,
      115.4,-10.4,115.9,-9.4,117.6,-9.4,119.9,-9.9,121.6,-12.4,124.9,-14.9,126.4,-37.1,132.9,-40.1,134.6,-45.4,138.6,
      -47.1,139.4,-48.1,140.4,-49.4,143.6,-55.1,163.9,-60.4,194.1,-60.4,197.6,-53.1,223.6,-46.6,238.4,-47.1,238.9,
      -90.6,238.9,-90.9,239.1,-90.9,255.4,-90.4,255.9,-87.6,255.9,-86.6,256.9,-85.9,260.1,-85.9,261.9,-83.1,272.1,
      -82.9,274.9,-80.1,285.1,-80.1,286.9,-77.6,296.1,-77.1,299.9,-74.4,310.1,-74.1,312.9,-72.6,318.4,-72.1,318.6,
      -60.1,318.6,-58.1,319.4,-50.4,319.4,-49.6,320.1,-49.6,510.6,-49.1,511.1,47.6,511.1,48.1,510.6,48.1,320.1,48.9,
      319.4,56.4,319.4,58.1,318.6,69.6,318.6,70.1,318.4,70.6,317.4,72.1,310.4,73.4,306.9,74.9,299.9,76.4,295.6,78.4,
      286.9,79.9,282.6,80.1,280.1,83.1,270.4,83.1,268.9,85.9,259.9,86.1,257.4,86.6,256.4,87.4,255.9,90.1,255.9,90.6,
      255.4,90.6,239.1,90.4,238.9,83.4,238.9,82.9,238.4,84.9,228.1,86.1,216.1,85.9,205.6,84.6,198.4,83.1,193.9,83.6,
      190.4,82.9,188.9,74.6,180.9,72.1,179.6,69.4,179.9,67.4,181.4,66.6,183.1,66.9,185.9,68.6,188.1,76.4,192.9,79.1,
      195.1,80.6,199.9,81.4,204.4,81.4,206.9,81.6,207.1,81.4,220.1,80.4,227.9,78.4,238.1,77.6,238.9,47.1,238.9,46.6,
      238.4,53.1,223.6,60.4,197.6,60.4,194.1,57.1,176.6,55.4,165.1,54.4,160.9,51.9,153.1,49.4,143.6,47.6,139.6,45.6,
      138.6,40.4,134.6,37.4,132.9,24.6,129.4,14.6,126.1,12.6,124.9,10.1,121.6,9.6,119.9,9.6,117.6,10.6,115.9,11.6,
      115.4,16.1,115.4,21.4,113.6,22.9,112.1,24.6,108.4,24.9,104.4,24.6,104.1,24.4,96.6,23.9,94.1,23.4,87.4,22.4,82.1,
      22.1,78.9,21.1,74.9,20.9,71.1,19.9,67.6,17.9,63.6,15.6,60.6,11.9,57.1,7.4,54.6,4.4,53.6,1.9,53.1],
    [37.1,183.1,38.4,183.6,40.1,185.9,43.1,194.9,43.4,198.9,40.4,219.1,37.1,229.1,35.4,231.4,33.4,232.1,31.6,232.1,
      29.9,230.4,29.1,226.6,28.4,220.1,27.9,208.4,27.6,208.1,27.9,203.1,29.4,191.4,30.1,188.4,31.9,185.6,33.4,184.1,
      35.6,183.1],
    [-37.1,183.1,-35.6,183.1,-33.4,184.1,-30.9,186.9,-29.9,188.6,-29.1,191.6,-27.6,203.4,-27.4,207.9,-27.6,208.1,
      -28.4,222.6,-29.4,229.9,-29.9,231.1,-31.1,232.1,-34.4,231.9,-35.4,231.4,-37.1,229.1,-40.4,219.1,-43.4,198.9,
      -43.1,194.9,-40.1,185.9,-38.4,183.6],
    [-8.9,130.4,-3.6,132.9,4.1,132.9,8.6,130.6,9.4,130.6,9.9,131.1,9.9,133.1,8.1,140.6,2.4,170.1,1.9,171.6,0.9,172.4,
      -1.1,172.1,-2.1,170.1,-9.9,131.4]
  ];
  var WOMAN_WITH_CHILD = [
    [11.4,53.4,14.4,55.4,16.6,55.6,18.6,56.6,24.9,60.9,25.9,62.1,26.4,62.1,27.6,63.9,27.6,65.6,28.9,69.4,28.4,73.9,
      27.1,77.6,27.9,80.9,25.1,85.4,23.1,87.4,23.1,89.1,23.9,90.6,23.9,94.9,24.1,95.1,23.9,97.1,22.6,98.9,21.9,98.9,
      20.1,99.9,19.4,100.9,19.4,101.9,20.4,102.6,21.9,102.6,26.4,101.1,29.1,101.4,30.1,102.1,30.6,103.1,31.1,106.9,
      30.9,107.9,30.1,108.6,28.1,108.6,27.1,109.9,25.9,109.9,24.9,109.1,22.9,108.9,20.1,109.9,19.6,110.4,14.6,111.1,
      11.6,113.4,11.1,116.1,10.1,118.1,8.4,120.4,8.4,120.9,4.4,124.9,5.6,125.1,5.6,126.6,6.1,128.4,9.4,135.6,13.4,
      140.4,15.1,145.4,18.4,151.1,20.1,153.1,20.9,153.4,22.4,153.1,29.9,149.6,34.6,146.6,35.9,144.9,37.4,143.6,38.6,
      143.4,41.6,144.6,43.9,144.9,50.6,143.1,54.9,142.6,58.1,142.6,60.4,143.4,63.6,146.1,66.1,147.6,67.9,149.6,69.4,
      155.1,71.1,159.1,71.6,163.1,73.4,166.9,73.6,170.1,73.1,173.4,71.9,176.9,70.9,182.4,68.9,189.6,68.6,192.4,67.1,
      198.4,64.6,200.6,62.6,203.6,61.9,205.4,57.9,208.9,57.1,210.6,55.6,211.9,54.4,212.1,52.6,211.6,49.4,208.4,46.6,
      208.6,44.4,207.6,42.6,207.6,40.9,208.9,38.1,213.9,36.4,218.9,34.9,221.9,21.6,240.9,20.9,242.4,19.9,246.6,19.9,
      249.6,18.9,251.6,19.4,263.9,21.9,274.6,25.4,279.9,27.1,285.9,29.1,299.6,29.4,306.1,31.1,315.1,31.1,317.9,31.6,
      319.9,31.9,325.9,32.9,334.1,34.6,340.6,35.9,347.1,37.6,351.9,38.4,355.9,38.4,357.6,40.1,365.1,39.6,366.6,38.6,
      367.6,36.6,368.9,34.6,370.9,32.9,371.6,28.4,372.4,22.1,372.6,21.9,372.9,18.1,372.9,14.1,371.9,8.1,372.4,6.4,
      372.9,3.1,374.6,2.1,375.6,1.9,377.1,2.6,378.9,5.6,383.4,9.9,392.9,15.4,409.6,18.1,420.9,22.1,439.9,25.6,452.4,
      27.4,460.1,30.4,469.1,34.4,477.9,36.4,483.6,37.4,487.4,38.1,493.1,37.1,495.9,35.9,497.1,32.1,498.9,29.4,500.6,
      19.4,508.9,17.4,509.9,14.4,510.6,11.4,510.6,9.4,511.1,3.1,511.1,0.4,509.9,-0.9,508.4,-2.9,504.6,-4.1,503.4,-5.4,
      502.9,-7.1,503.4,-10.4,506.9,-12.1,507.9,-20.1,509.1,-26.1,509.4,-31.9,507.6,-33.6,505.9,-33.9,504.6,-33.6,
      503.4,-32.9,502.1,-24.4,496.1,-19.9,491.9,-17.1,488.1,-15.1,483.6,-13.6,477.4,-13.4,471.6,-12.9,469.6,-12.9,
      442.9,-13.4,439.9,-15.1,435.4,-16.4,430.1,-16.6,427.6,-17.4,425.4,-20.1,409.9,-20.9,402.1,-21.6,399.1,-23.6,
      394.4,-26.4,389.4,-29.4,385.6,-36.1,378.6,-39.4,373.9,-41.9,372.9,-46.6,372.1,-49.6,370.6,-52.1,369.9,-56.6,
      369.9,-57.9,369.4,-58.6,368.6,-59.1,367.4,-58.4,357.6,-57.6,353.6,-57.6,350.9,-56.9,346.9,-56.6,343.1,-52.9,
      325.1,-51.1,313.9,-49.6,308.4,-48.9,303.4,-45.9,290.1,-43.4,283.6,-39.6,276.4,-40.1,264.6,-40.4,264.4,-40.4,
      258.6,-39.9,255.1,-38.6,251.9,-38.4,250.1,-39.1,248.1,-40.4,246.4,-40.4,244.6,-37.6,239.4,-36.4,235.6,-29.1,
      220.1,-29.1,215.9,-30.6,210.9,-30.1,205.9,-28.4,201.6,-27.1,200.1,-22.6,196.4,-14.4,190.9,-8.4,185.6,-2.9,181.6,
      -0.4,179.1,0.1,177.4,-3.6,169.9,-5.1,168.1,-7.6,166.1,-8.9,162.9,-8.9,160.1,-8.4,157.9,-8.6,155.6,-10.9,149.1,
      -12.6,141.4,-15.4,134.6,-14.4,130.6,-13.6,125.4,-13.9,124.9,-15.6,124.9,-16.4,124.6,-16.6,124.1,-17.6,124.1,
      -20.6,123.1,-23.4,122.9,-23.9,122.4,-25.4,122.1,-27.1,121.4,-31.4,117.9,-32.9,117.6,-33.6,116.9,-35.1,116.6,
      -41.1,114.4,-52.1,114.1,-52.6,113.6,-54.1,113.6,-56.9,115.6,-58.1,118.1,-60.4,120.6,-61.1,121.1,-62.9,121.4,
      -64.9,120.4,-65.9,118.9,-66.1,114.9,-65.4,111.4,-62.6,105.9,-60.6,103.4,-59.6,102.6,-55.4,101.9,-54.9,101.4,
      -50.6,100.9,-47.9,100.1,-47.4,99.6,-44.4,99.1,-39.6,97.6,-34.6,97.9,-34.1,98.4,-29.6,98.4,-29.4,97.9,-28.6,97.9,
      -26.9,96.9,-25.6,95.6,-24.9,93.6,-23.4,92.4,-22.6,92.1,-15.4,92.1,-13.4,91.4,-10.9,88.9,-10.6,87.6,-6.6,84.6,
      -5.9,82.9,-3.1,80.6,-2.6,79.6,1.1,75.6,1.6,74.4,1.9,68.1,2.1,66.9,2.9,65.6,3.1,61.9,3.6,60.9,5.1,59.6,6.4,57.9,
      9.4,55.6,9.9,54.1],
    [5.1,448.6,3.6,448.9,2.6,450.9,2.6,456.6,2.4,456.9,2.4,461.1,1.9,463.1,1.9,471.1,1.6,471.4,1.9,486.4,2.9,491.1,
      3.9,492.1,4.9,492.1,5.9,491.4,10.6,483.1,11.9,479.1,12.1,473.6,12.4,473.4,12.1,468.1,10.6,461.1,7.1,451.6,6.1,
      449.6]
  ];
  var MAN_WITH_CHILD = [
    [-1.4,53.4,0.1,54.1,0.6,55.6,2.6,56.9,4.9,59.6,6.4,60.9,6.9,61.9,7.1,65.6,7.9,66.9,8.1,68.1,8.4,74.4,8.9,75.6,
      12.6,79.6,13.1,80.6,15.9,82.9,16.6,84.6,20.6,87.6,20.9,88.9,23.4,91.4,25.4,92.1,32.6,92.1,33.4,92.4,34.9,93.6,
      35.6,95.6,36.9,96.9,38.6,97.9,39.4,97.9,39.6,98.4,44.1,98.4,44.6,97.9,49.6,97.6,54.4,99.1,57.4,99.6,58.6,100.4,
      61.9,101.1,64.9,101.4,65.4,101.9,69.6,102.6,70.6,103.4,72.6,105.9,75.4,111.4,76.1,114.9,75.9,118.9,74.9,120.4,
      72.9,121.4,71.1,121.1,70.4,120.6,68.1,118.1,66.9,115.6,64.1,113.6,62.6,113.6,62.1,114.1,51.1,114.4,47.9,115.4,
      47.4,115.9,43.6,116.9,42.9,117.6,41.4,117.9,37.1,121.4,35.4,122.1,33.9,122.4,33.4,122.9,30.6,123.1,27.6,124.1,
      26.6,124.1,26.4,124.6,25.6,124.9,22.9,124.9,22.6,125.1,22.9,126.9,24.4,130.9,26.9,143.1,27.6,150.4,27.6,155.6,
      27.9,155.9,28.4,164.6,27.9,166.4,26.4,168.9,17.4,178.9,12.4,185.4,10.9,188.1,10.4,189.9,10.4,191.9,11.6,195.1,
      17.6,202.1,21.1,208.1,22.1,211.1,24.1,220.1,25.9,224.9,29.1,231.9,29.9,234.6,30.6,248.6,33.6,263.4,33.6,267.9,
      33.1,271.6,33.4,275.6,35.6,283.9,36.1,288.1,39.4,303.9,40.6,312.1,43.4,322.1,44.9,330.4,46.4,336.4,47.6,351.1,
      49.4,362.4,49.9,363.6,49.6,365.6,49.1,366.1,47.1,366.6,45.9,368.1,45.4,371.9,45.4,375.1,44.6,379.1,44.9,384.4,
      46.6,392.9,46.6,398.1,45.6,405.1,45.4,415.1,44.9,417.1,44.9,420.4,44.6,420.6,44.9,430.9,43.9,436.9,43.6,444.1,
      42.6,447.9,41.9,454.9,40.1,462.9,39.4,470.1,38.6,472.9,38.6,477.4,39.9,482.4,40.9,484.9,42.6,488.1,45.6,492.4,
      49.9,496.9,60.4,505.1,61.4,506.4,61.9,508.1,61.6,509.4,60.4,510.9,59.1,511.4,56.4,511.1,54.4,510.1,52.1,510.1,
      48.4,511.4,45.9,511.4,42.9,510.4,38.6,508.1,35.4,507.1,31.4,507.4,27.9,508.1,24.6,508.1,21.1,506.6,19.4,504.6,
      18.6,502.6,18.9,496.6,23.9,486.6,24.6,481.9,24.6,478.9,23.9,473.4,23.9,465.1,25.1,452.4,24.9,452.1,24.9,447.6,
      23.9,439.1,23.9,431.4,24.1,431.1,24.1,427.6,25.6,419.6,25.6,414.6,23.6,408.1,22.9,403.1,22.6,386.9,22.4,386.6,
      22.4,381.6,21.4,376.4,21.6,376.1,21.4,375.4,20.1,374.1,18.6,373.6,17.6,372.1,16.6,364.1,14.4,353.6,13.1,350.1,
      10.4,344.9,9.4,342.1,7.1,339.9,4.4,340.1,3.1,341.4,2.1,343.9,1.1,348.4,-1.4,354.9,-2.9,361.1,-2.9,367.6,-2.6,
      369.9,-1.9,371.9,-2.6,372.9,-4.6,373.4,-5.4,374.4,-6.1,378.9,-8.4,386.1,-9.1,390.4,-9.1,393.1,-10.1,397.4,-10.9,
      402.9,-13.4,409.6,-14.9,412.6,-19.9,420.1,-22.1,425.1,-26.1,440.9,-30.9,453.1,-33.6,465.1,-33.6,467.1,-34.1,
      469.1,-34.1,476.9,-33.4,480.4,-33.4,483.6,-32.4,487.9,-30.6,491.6,-27.6,495.1,-23.6,497.9,-20.1,499.4,-18.6,
      500.9,-17.9,503.4,-18.4,506.4,-19.6,508.4,-21.1,509.4,-28.9,510.9,-32.4,509.6,-36.4,507.6,-38.4,507.1,-42.6,
      507.1,-44.9,507.6,-50.6,507.4,-53.6,505.4,-54.6,503.9,-55.4,501.6,-55.4,498.4,-54.9,496.1,-51.1,486.6,-50.1,
      481.4,-50.1,476.6,-49.6,474.6,-49.6,470.1,-49.1,468.4,-48.9,462.9,-48.4,461.1,-48.4,457.1,-46.6,446.1,-45.6,
      442.1,-45.6,440.4,-43.4,429.1,-41.6,423.4,-40.6,421.4,-35.4,406.6,-33.4,397.4,-29.6,387.1,-28.1,380.1,-28.1,
      376.9,-27.9,376.6,-28.1,374.1,-27.6,369.4,-29.6,364.9,-32.1,361.1,-32.1,360.1,-31.6,359.9,-30.6,353.9,-30.9,
      347.4,-31.9,342.9,-34.4,335.4,-35.4,331.1,-38.4,322.9,-38.1,309.9,-36.9,304.6,-36.6,301.4,-34.4,293.6,-32.4,
      289.4,-31.4,285.6,-31.4,281.9,-32.4,275.1,-32.1,267.4,-33.9,258.1,-33.9,253.9,-34.4,248.9,-37.9,232.1,-38.9,
      224.6,-39.9,221.6,-42.1,217.4,-43.4,214.1,-44.1,207.9,-44.9,204.9,-50.1,192.1,-52.6,187.6,-55.4,185.1,-62.4,
      181.9,-68.1,178.1,-70.6,175.4,-72.6,171.6,-74.6,165.9,-75.4,160.6,-74.1,156.1,-67.6,142.9,-66.1,138.6,-63.1,
      134.9,-57.9,132.1,-55.9,131.4,-50.9,130.4,-43.6,130.6,-40.1,132.4,-36.6,135.6,-34.9,136.6,-32.9,136.6,-28.6,
      135.1,-27.4,135.1,-26.4,135.6,-25.1,138.6,-23.9,139.9,-22.4,140.6,-21.4,140.6,-5.9,132.9,0.9,128.1,2.1,126.6,
      2.6,125.1,5.4,125.1,5.6,124.9,1.6,120.9,1.6,120.4,-0.1,118.1,-1.1,116.1,-1.6,113.4,-3.6,111.6,-4.6,111.1,-9.6,
      110.4,-10.1,109.9,-12.9,108.9,-14.1,108.9,-15.9,109.9,-17.1,109.9,-18.1,108.6,-20.1,108.6,-20.9,107.9,-21.1,
      106.9,-20.6,103.1,-20.1,102.1,-19.1,101.4,-16.4,101.1,-11.9,102.6,-10.4,102.6,-9.4,101.9,-9.4,100.9,-10.6,99.4,
      -12.6,98.9,-13.9,97.1,-14.1,96.4,-13.9,90.6,-13.1,89.1,-13.1,87.4,-15.1,85.4,-17.9,80.9,-17.1,77.6,-18.4,73.9,
      -18.9,69.4,-17.6,65.6,-17.6,63.9,-16.4,62.1,-15.9,62.1,-14.9,60.9,-8.6,56.6,-6.6,55.6,-4.4,55.4],
    [9.9,146.1,8.9,146.4,7.1,147.9,-2.4,158.4,-3.1,159.9,-3.4,165.6,-3.9,168.1,-3.4,169.9,-2.1,171.1,-0.6,171.1,0.6,
      170.4,4.4,166.6,8.6,163.9,10.4,162.1,11.1,160.1,11.1,157.4,10.9,157.1,11.1,147.9,10.9,147.1]
  ];
  // In the order the edges are seen: one figure per half turn.
  var FIGURES = [MAN_SPEAKING, WOMAN_WITH_CHILD, WOMAN_SPEAKING, MAN_WITH_CHILD];

  // Fills one channel of F with the signed distance to a figure. The
  // outlines have hundreds of points, so the edges are kept in short runs
  // with a bounding box, and a run farther away than the nearest edge found
  // so far is skipped; the texture is made on the page's main thread.
  function* fillFigure(F, channel, rings) {
    var RUN = 8, edges = [], runs = [];
    rings.forEach(function (p) {
      for (var i = 0, n = p.length; i < n; i += 2) edges.push([p[i], p[i + 1], p[(i + 2) % n], p[(i + 3) % n]]);
    });
    for (var e = 0; e < edges.length; e += RUN) {
      var b = [Infinity, Infinity, -Infinity, -Infinity], run = edges.slice(e, e + RUN);
      run.forEach(function (g) {
        b[0] = Math.min(b[0], g[0], g[2]); b[1] = Math.min(b[1], g[1], g[3]);
        b[2] = Math.max(b[2], g[0], g[2]); b[3] = Math.max(b[3], g[1], g[3]);
      });
      runs.push({ b: b, edges: run });
    }
    var nearest = 0;
    function distance2(z, y, run, best) {
      var b = run.b, dx = Math.max(b[0] - z, z - b[2], 0), dy = Math.max(b[1] - y, y - b[3], 0);
      if (dx * dx + dy * dy >= best) return best;
      for (var i = 0; i < run.edges.length; i++) {
        var g = run.edges[i], ex = g[2] - g[0], ey = g[3] - g[1], wx = z - g[0], wy = y - g[1];
        var t = Math.max(0, Math.min(1, (wx * ex + wy * ey) / (ex * ex + ey * ey)));
        var bx = wx - ex * t, by = wy - ey * t;
        best = Math.min(best, bx * bx + by * by);
      }
      return best;
    }
    for (var r = 0, at = channel; r < FIG_TEX.h; r++) {
      var y = FIG_TEX.y + r + 0.5;
      // Where this row crosses the outlines: inside after an odd number.
      var cross = [];
      edges.forEach(function (g) {
        if ((g[1] > y) !== (g[3] > y)) cross.push(g[0] + (y - g[1]) * (g[2] - g[0]) / (g[3] - g[1]));
      });
      cross.sort(function (a, b) { return a - b; });
      for (var c = 0, k = 0; c < FIG_TEX.w; c++, at += 4) {
        var z = FIG_TEX.x + c + 0.5;
        while (k < cross.length && cross[k] < z) k++;
        var d = distance2(z, y, runs[nearest], Infinity), from = nearest;
        for (var i = 0; i < runs.length; i++) {
          if (i === from) continue;
          var e2 = distance2(z, y, runs[i], d);
          if (e2 < d) { d = e2; nearest = i; }
        }
        F[at] = Math.sqrt(d) * (k % 2 ? -1 : 1);
      }
      yield;
    }
  }

  function* logoField() {
    var L = new Float32Array(LOGO_TEX.w * LOGO_TEX.h * 4), i = 0;
    for (var r = 0; r < LOGO_TEX.h; r++) {
      var y = LOGO_TEX.y + r + 0.5;
      for (var c = 0; c < LOGO_TEX.w; c++, i += 4) {
        var x = LOGO_TEX.x + c + 0.5;
        for (var k = 0; k < 3; k++) L[i + k] = sdPoly(x, y, LOGO[k].pts) - STROKE;
      }
      yield;
    }
    return L;
  }
  // The four figures in one texture, one per channel.
  function* figureField() {
    var F = new Float32Array(FIG_TEX.w * FIG_TEX.h * 4);
    for (var i = 0; i < FIGURES.length; i++) yield* fillFigure(F, i, FIGURES[i]);
    return F;
  }

  // Both fields, computed in slices of a few milliseconds with the page free to answer in between.
  var fields = null;
  function computeFields(done) {
    var work = (function* () { return { logo: yield* logoField(), figures: yield* figureField() }; })();
    (function slice() {
      var stop = performance.now() + 8, step;
      do { step = work.next(); } while (!step.done && performance.now() < stop);
      if (!step.done) { setTimeout(slice, 0); return; }
      fields = step.value;
      done();
    })();
  }

  function hexToVec(h) {
    return [1, 3, 5].map(function (o) { return parseInt(h.substr(o, 2), 16) / 255; });
  }
  // Any CSS colour to [r, g, b] in 0–1, through a 2D context's fillStyle,
  // which normalises it to #rrggbb or rgba(); invalid values keep the fallback.
  var probe = null;
  function cssColor(value, fallback) {
    value = (value || '').trim();
    if (!value) return fallback;
    if (!probe) probe = document.createElement('canvas').getContext('2d');
    probe.fillStyle = '#010203';
    probe.fillStyle = value;
    var s = probe.fillStyle;
    if (s === '#010203' && !/^#010203$/i.test(value)) return fallback;
    if (s[0] === '#') return hexToVec(s);
    var m = s.match(/[\d.]+/g);
    return m ? [m[0] / 255, m[1] / 255, m[2] / 255] : fallback;
  }

  var VS = '#version 300 es\n' +
    'void main(){vec2 p=vec2((gl_VertexID<<1)&2,gl_VertexID&2);gl_Position=vec4(p*2.-1.,0.,1.);}';

  // ray(at) is the colour seen through a point of the image, in pixels.
  var RAY = '#version 300 es\n' +
    'precision highp float;\n' +
    'uniform sampler2D uLogo,uFig;\n' +
    'uniform vec2 uRes,uHalf;\n' +
    'uniform float uAng,uDist;\n' +
    'uniform vec4 uSide;\n' +
    'uniform vec3 uCol0,uCol1,uCol2;\n' +
    'out vec4 o;\n' +
    'const vec2 LO=vec2(' + LOGO_TEX.x + '.,' + LOGO_TEX.y + '.),LS=vec2(' + LOGO_TEX.w + '.,' + LOGO_TEX.h + '.);\n' +
    'const vec2 FO=vec2(' + FIG_TEX.x + '.,' + FIG_TEX.y + '.),FSZ=vec2(' + FIG_TEX.w + '.,' + FIG_TEX.h + '.);\n' +
    'const vec2 C=vec2(' + CENTER[0] + '.,' + CENTER[1] + '.);\n' +
    'const vec3 BOX=vec3(' + BOX[0] + '.,' + BOX[1] + '.,' + BOX[2] + '.);\n' +
    'const float R=3.;\n' +
    // Outside a texture, clamp and add the distance to the clamped point.
    'vec3 logoAt(vec2 q){vec2 c=clamp(q,LO+.5,LO+LS-.5);return textureLod(uLogo,(c-LO)/LS,0.).rgb+length(q-c);}\n' +
    'float figAt(vec2 q){vec2 c=clamp(q,FO+.5,FO+FSZ-.5);return dot(textureLod(uFig,(c-FO)/FSZ,0.),uSide)+length(q-c);}\n' +
    // a: logo outline (side walls), b: figure outline (front and back faces).
    'vec2 parts(vec3 p){vec2 q=vec2(p.x+C.x,C.y-p.y);vec3 l=logoAt(q);return vec2(min(min(l.r,l.g),l.b),figAt(vec2(p.z,q.y)))+R;}\n' +
    // Intersection of the two extrusions, edges rounded by R.
    'float map(vec3 p){vec2 ab=parts(p);return length(max(ab,0.))+min(max(ab.x,ab.y),0.)-R;}\n' +
    'vec3 base(vec3 p){vec3 l=logoAt(vec2(p.x+C.x,C.y-p.y));return l.b<.8?uCol2:l.g<.8?uCol1:uCol0;}\n' +
    'vec4 ray(vec2 at){\n' +
    ' vec2 uv=at/uRes*2.-1.;\n' +
    ' vec3 sp=vec3(uv*uHalf,0.),ro,rd;\n' +
    ' if(uDist>0.){ro=vec3(0.,0.,uDist);rd=normalize(sp-ro);}else{ro=sp+vec3(0.,0.,1000.);rd=vec3(0.,0.,-1.);}\n' +
    ' float c=cos(uAng),s=sin(uAng);mat3 Ry=mat3(c,0.,-s,0.,1.,0.,s,0.,c);\n' +
    // object = transpose(Ry) * world  (v*M == transpose(M)*v)
    ' vec3 oo=ro*Ry,od=rd*Ry;\n' +
    ' vec3 inv=1./od,t0=(-BOX-oo)*inv,t1=(BOX-oo)*inv,tmn=min(t0,t1),tmx=max(t0,t1);\n' +
    ' float tn=max(max(tmn.x,tmn.y),tmn.z),tf=min(min(tmx.x,tmx.y),tmx.z);\n' +
    ' if(tf<max(tn,0.))return vec4(0.);\n' +
    ' float t=max(tn,0.);bool hit=false;\n' +
    ' for(int i=0;i<300;i++){if(t>tf)break;float d=map(oo+od*t);if(d<.05){hit=true;break;}t+=max(d,1.);}\n' +
    ' if(!hit)return vec4(0.);\n' +
    ' vec3 p=oo+od*t,bc=base(p);vec2 ab=parts(p);\n' +
    // Faces keep the flat logo colour; walls get one darker tone, the same
    // whichever way they face, so the thickness reads without stripes.
    ' float face=smoothstep(-R,R,ab.y-ab.x);\n' +
    ' vec3 wall=bc*.85;\n' +
    ' return vec4(mix(wall,bc,face),1.);}\n';

  // The first drawing: one ray through the middle of each pixel.
  var FS_FIRST = RAY + 'void main(){o=ray(gl_FragCoord.xy);}\n';

  // The second: where a pixel and its neighbours are alike, that colour; on an edge, the mean of 8 rays, placed so that no
  // two share a row or a column of the pixel, which gives a nearly upright or level edge 8 steps too.
  var FS_SMOOTH = RAY +
    'uniform sampler2D uFirst;\n' +
    'void main(){\n' +
    ' ivec2 at=ivec2(gl_FragCoord.xy),last=ivec2(uRes)-1;\n' +
    ' vec4 mid=texelFetch(uFirst,at,0),lo=mid,hi=mid;\n' +
    ' for(int y=-1;y<2;y++)for(int x=-1;x<2;x++){vec4 n=texelFetch(uFirst,clamp(at+ivec2(x,y),ivec2(0),last),0);lo=min(lo,n);hi=max(hi,n);}\n' +
    ' vec4 gap=hi-lo;\n' +
    ' if(max(max(gap.r,gap.g),max(gap.b,gap.a))<.02){o=mid;return;}\n' +
    ' vec4 sum=vec4(0.);\n' +
    ' for(int i=0;i<8;i++)sum+=ray(vec2(at)+(vec2(i,(i*3)%8)+.5)/8.);\n' +
    ' o=sum/8.;}\n';

  function compile(gl, type, src) {
    var s = gl.createShader(type);
    gl.shaderSource(s, src);
    gl.compileShader(s);
    if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(s));
    return s;
  }
  function program(gl, fragment) {
    var prog = gl.createProgram(), u = {};
    gl.attachShader(prog, compile(gl, gl.VERTEX_SHADER, VS));
    gl.attachShader(prog, compile(gl, gl.FRAGMENT_SHADER, fragment));
    gl.linkProgram(prog);
    if (!gl.getProgramParameter(prog, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(prog));
    gl.useProgram(prog);
    ['uLogo', 'uFig', 'uFirst', 'uRes', 'uHalf', 'uAng', 'uSide', 'uDist', 'uCol0', 'uCol1', 'uCol2'].forEach(function (n) {
      u[n] = gl.getUniformLocation(prog, n);
    });
    gl.uniform1i(u.uLogo, 0);
    gl.uniform1i(u.uFig, 1);
    gl.uniform1i(u.uFirst, 2);
    return { prog: prog, u: u };
  }
  function texture(gl, unit, w, h, data) {
    var t = gl.createTexture();
    gl.activeTexture(gl.TEXTURE0 + unit);
    gl.bindTexture(gl.TEXTURE_2D, t);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA16F, w, h, 0, gl.RGBA, gl.FLOAT, data);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
  }

  // Keyframes: angle (degrees), hold (s), move to the next (s).
  var TIMELINES = {
    spin: [[0, 1.4, .9], [90, 1.2, 1.6], [270, 1.2, .9],
      [360, 1.4, .9], [450, 1.2, 1.6], [630, 1.2, .9], [720, 0, 0]],
    swing: [[0, 1.4, .9], [90, 1.2, .9], [0, 1.4, .9], [-90, 1.2, .9], [0, 0, 0]]
  };
  function angleAt(tl, t) {
    for (var i = 0; i < tl.length - 1; i++) {
      var k = tl[i];
      if (t < k[1]) return k[0];
      t -= k[1];
      if (t < k[2]) return k[0] + (tl[i + 1][0] - k[0]) * (0.5 - 0.5 * Math.cos(Math.PI * t / k[2]));
      t -= k[2];
    }
    return tl[tl.length - 1][0];
  }
  function loopLength(tl) {
    return tl.reduce(function (s, k) { return s + k[1] + k[2]; }, 0);
  }

  function svgFallback() {
    return '<svg viewBox="28 44 604 474" aria-hidden="true"><g stroke-width="10" stroke-linejoin="round">' +
      LOGO.map(function (p) {
        var d = 'M' + p.pts.join(' ').replace(/(\d+) (\d+)/g, '$1 $2L').replace(/L$/, 'Z');
        var c = 'var(--lt2-' + p.name + ',' + p.color + ')';
        return '<path class="p-' + p.name + '" d="' + d + '"/>';
      }).join('') + '</g></svg>';
  }

  // One WebGL context for every logo on the page: browsers allow only about
  // 16, and the distance fields are computed and uploaded once. Each logo is
  // rendered into the corner of this offscreen canvas and copied to its own.
  var renderer = null;
  function getRenderer() {
    if (renderer) return renderer;
    var canvas = document.createElement('canvas');
    var gl = canvas.getContext('webgl2', { alpha: true, premultipliedAlpha: true, antialias: false });
    if (!gl) throw new Error('WebGL 2 is not available');
    var first = program(gl, FS_FIRST), smooth = program(gl, FS_SMOOTH);
    texture(gl, 0, LOGO_TEX.w, LOGO_TEX.h, fields.logo);
    texture(gl, 1, FIG_TEX.w, FIG_TEX.h, fields.figures);
    // The first drawing goes into a texture, as large as the canvas (_draw), which the second one reads.
    gl.activeTexture(gl.TEXTURE2);
    var image = gl.createTexture(), target = gl.createFramebuffer();
    gl.bindTexture(gl.TEXTURE_2D, image);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
    gl.bindFramebuffer(gl.FRAMEBUFFER, target);
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, image, 0);
    renderer = { canvas: canvas, gl: gl, first: first, smooth: smooth, target: target, size: '' };
    return renderer;
  }

  var reduceMotion = window.matchMedia ? window.matchMedia('(prefers-reduced-motion: reduce)') : { matches: false };
  var darkScheme = window.matchMedia ? window.matchMedia('(prefers-color-scheme: dark)') : {};

  class LogoSpin extends HTMLElement {
    static get observedAttributes() { return ['motion', 'period', 'angle', 'perspective', 'label']; }

    constructor() {
      super();
      var root = this.attachShadow({ mode: 'open' });
      var css = ':host{display:inline-block;width:200px;aspect-ratio:' + (2 * BOX[0] + 24) + '/' + (2 * BOX[1] + 24) +
        ';vertical-align:middle;position:relative}canvas,svg{display:block;width:100%;height:100%}svg.front{position:absolute;inset:0;pointer-events:none}' +
        LOGO.map(function (p) {
          var c = 'var(--lt2-' + p.name + ',' + p.color + ')';
          return '.p-' + p.name + '{fill:' + c + ';stroke:' + c + '}';
        }).join('');
      if ('adoptedStyleSheets' in root && typeof CSSStyleSheet === 'function' && 'replaceSync' in CSSStyleSheet.prototype) {
        var sheet = new CSSStyleSheet();
        sheet.replaceSync(css);
        root.adoptedStyleSheets = [sheet];
      } else {
        var style = document.createElement('style');
        style.textContent = css;
        root.appendChild(style);
      }
      this._time = 0;
      this._last = 0;
      this._visible = true;
      this._raf = 0;
      this._frame = this._frame.bind(this);
    }

    connectedCallback() {
      this.setAttribute('role', 'img');
      this._applyLabel();
      if (!this._r && !this._fallback) this._init();
      var self = this;
      if ('IntersectionObserver' in window) {
        this._io = new IntersectionObserver(function (e) {
          self._visible = e[e.length - 1].isIntersecting;
          self._schedule();
        });
        this._io.observe(this);
      }
      if ('ResizeObserver' in window) {
        this._ro = new ResizeObserver(function () { self._resize(); self._schedule(true); });
        this._ro.observe(this);
      }
      // Redraw when motion preference or the page's theme (and so the
      // colour custom properties) changes.
      this._onMotion = function () { self._schedule(true); };
      if (reduceMotion.addEventListener) reduceMotion.addEventListener('change', this._onMotion);
      if (darkScheme.addEventListener) darkScheme.addEventListener('change', this._onMotion);
      if ('MutationObserver' in window) {
        this._mo = new MutationObserver(this._onMotion);
        this._mo.observe(document.documentElement, { attributes: true, attributeFilter: ['data-theme', 'class', 'style'] });
      }
      this._schedule(true);
    }

    disconnectedCallback() {
      cancelAnimationFrame(this._raf);
      this._raf = 0;
      if (this._io) this._io.disconnect();
      if (this._ro) this._ro.disconnect();
      if (this._mo) this._mo.disconnect();
      if (reduceMotion.removeEventListener) reduceMotion.removeEventListener('change', this._onMotion);
      if (darkScheme.removeEventListener) darkScheme.removeEventListener('change', this._onMotion);
    }

    // The three piece colours, from --lt2-slate/leaf/brand or the defaults.
    _colors() {
      var cs = getComputedStyle(this), key = '', vals = LOGO.map(function (p) {
        var v = cs.getPropertyValue('--lt2-' + p.name);
        key += v + '|';
        return v;
      });
      if (key !== this._colorKey) {
        this._colorKey = key;
        this._rgb = LOGO.map(function (p, i) { return cssColor(vals[i], hexToVec(p.color)); });
      }
      return this._rgb;
    }

    attributeChangedCallback(name) {
      if (name === 'label') this._applyLabel();
      if (name === 'motion') this._time = 0;
      this._schedule(true);
    }

    _applyLabel() {
      this.setAttribute('aria-label', this.getAttribute('label') || 'Lietuva 2.0 logotipas');
    }

    _init() {
      try {
        this._r = getRenderer();
        var canvas = document.createElement('canvas');
        this._ctx = canvas.getContext('2d');
        this.shadowRoot.appendChild(canvas);
        this._canvas = canvas;
        // The exact front is shown as SVG, crisper than the ray-marched edge.
        var template = document.createElement('template');
        template.innerHTML = svgFallback().replace('viewBox="28 44 604 474"', 'class="front" viewBox="18 34 624 494"');
        this.shadowRoot.appendChild(template.content);
        this._front = this.shadowRoot.querySelector('.front');
        this._resize();
      } catch (err) {
        if (window.console) console.warn('lt2-logo-spin: showing the flat logo.', err);
        this._fallback = true;
        var fallback = document.createElement('template');
        fallback.innerHTML = svgFallback();
        this.shadowRoot.appendChild(fallback.content);
      }
    }

    _resize() {
      if (!this._canvas) return;
      var dpr = Math.min(window.devicePixelRatio || 1, 2);
      var w = Math.max(1, Math.round(this.clientWidth * dpr)), h = Math.max(1, Math.round(this.clientHeight * dpr));
      if (this._canvas.width !== w || this._canvas.height !== h) {
        this._canvas.width = w;
        this._canvas.height = h;
        this._drawn = '';
      }
    }

    _timeline() {
      return TIMELINES[this.getAttribute('motion')] || TIMELINES.spin;
    }

    _animated() {
      return !this._fallback && !this.hasAttribute('angle') && !reduceMotion.matches;
    }

    // force: draw one frame even when not animating (attributes or size changed).
    _schedule(force) {
      if (this._raf || !this.isConnected) return;
      if (this._animated() && this._visible) {
        this._last = 0;
        this._raf = requestAnimationFrame(this._frame);
      } else if (force && !this._fallback) {
        this._raf = requestAnimationFrame(this._frame);
      }
    }

    _frame(now) {
      this._raf = 0;
      var tl = this._timeline(), animated = this._animated();
      if (animated) {
        if (this._last) this._time += Math.min(now - this._last, 100) / 1000;
        this._last = now;
      }
      var period = parseFloat(this.getAttribute('period'));
      var len = loopLength(tl), scale = period > 0 ? len / period : 1;
      var deg = this.hasAttribute('angle') ? parseFloat(this.getAttribute('angle')) || 0
        : animated ? angleAt(tl, (this._time * scale) % len) : 0;
      this.currentAngle = deg;
      this._draw(deg * Math.PI / 180);
      if (animated && this._visible) this._raf = requestAnimationFrame(this._frame);
    }

    _draw(ang) {
      if (!this._r) return;
      var r = this._r, gl = r.gl, shared = r.canvas;
      if (gl.isContextLost()) return;
      var w = this._canvas.width, h = this._canvas.height;
      if (shared.width < w || shared.height < h) {
        shared.width = Math.max(shared.width, w);
        shared.height = Math.max(shared.height, h);
      }
      var size = shared.width + 'x' + shared.height;
      if (r.size !== size) {
        r.size = size;
        gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, shared.width, shared.height, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
      }
      var persp = this.getAttribute('perspective');
      var dist = persp === null || persp === '' ? 0 : Math.max(0, parseFloat(persp) || 0);
      var colors = this._colors(), drawn = [ang, dist, this._colorKey].join();
      if (this._drawn === drawn) return;
      this._drawn = drawn;
      var hx = BOX[0] + 12, hy = BOX[1] + 12;
      if (w / h > hx / hy) hx = hy * w / h; else hy = hx * h / w;
      // One figure per half turn, four in two turns. The switch is instant, at
      // the exact back and front, where the depth cannot show. (A gradual
      // blend would leave rows with no material mid-way where the two outlines
      // don't overlap, and the logo would lose a strip.)
      var turned = ((ang * 180 / Math.PI) % 720 + 720) % 720, degrees = turned % 360;
      var figure = Math.floor(turned / 180);
      var front = Math.min(degrees, 360 - degrees);
      this._front.style.opacity = front < 0.01 ? '1' : '0';
      this._canvas.style.opacity = front < 0.01 ? '0' : '1';
      gl.viewport(0, 0, w, h);
      var side = FIGURES.map(function (_, i) { return i === figure ? 1 : 0; });
      [[r.first, r.target], [r.smooth, null]].forEach(function (pass) {
        var u = pass[0].u;
        gl.bindFramebuffer(gl.FRAMEBUFFER, pass[1]);
        gl.useProgram(pass[0].prog);
        gl.uniform2f(u.uRes, w, h);
        gl.uniform2f(u.uHalf, hx, hy);
        gl.uniform1f(u.uAng, ang);
        gl.uniform4fv(u.uSide, side);
        gl.uniform1f(u.uDist, dist);
        colors.forEach(function (c, i) { gl.uniform3fv(u['uCol' + i], c); });
        gl.drawArrays(gl.TRIANGLES, 0, 3);
      });
      // The viewport is the bottom-left corner in GL, the bottom rows of the image.
      this._ctx.clearRect(0, 0, w, h);
      this._ctx.drawImage(shared, 0, shared.height - h, w, h, 0, 0, w, h);
    }
  }

  computeFields(function () { customElements.define('lt2-logo-spin', LogoSpin); });
})();
