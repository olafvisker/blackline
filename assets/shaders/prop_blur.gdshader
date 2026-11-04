// Spinning propeller as a camera sees it. Each blade is smeared over the shutter time:
// at low rpm the blades stay crisp and strobe/jitter between frames, at high rpm they blur
// into a translucent disc. Drawn on a flat quad over the motor (UV 0..1 across the prop).
shader_type spatial;
render_mode cull_disabled, depth_draw_opaque;

uniform vec4 blade_color : source_color = vec4(0.07, 0.07, 0.09, 1.0);
uniform vec4 tip_color : source_color = vec4(0.25, 0.25, 0.28, 1.0);
// Blade angle at the end of the exposure (rad) and the angle swept while the shutter was open.
uniform float angle = 0.0;
uniform float blur = 0.0;
uniform float spin = 1.0;
uniform int blades = 3;
uniform float hub = 0.13;
uniform float opacity = 0.95;

void fragment() {
	vec2 p = UV * 2.0 - 1.0;
	float r = length(p);
	if (r > 1.0) discard;
	float theta = atan(p.y, p.x) * spin;

	float width = mix(0.6, 0.17, r);  // radians: wide root, slim tip
	float sweep = r * r * 0.4;        // swept-back blade shape
	float b = clamp(blur, 0.0005, 12.0);
	float covered = 0.0;
	for (int k = 0; k < blades; k++) {
		float phi = mod(angle + float(k) * TAU / float(blades) + sweep, TAU);
		for (int j = -2; j <= 1; j++) {
			float c = theta + TAU * float(j);
			covered += max(min(c + width * 0.5, phi) - max(c - width * 0.5, phi - b), 0.0);
		}
	}
	float coverage = clamp(covered / b, 0.0, 1.0);
	float edge = 1.0 - smoothstep(0.94, 1.0, r);
	bool is_hub = r < hub;
	ALBEDO = is_hub ? vec3(0.12) : mix(blade_color.rgb, tip_color.rgb, smoothstep(0.75, 0.95, r));
	ROUGHNESS = 0.45;
	ALPHA = is_hub ? 1.0 : coverage * opacity * edge;
}
