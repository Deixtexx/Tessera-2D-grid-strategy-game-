shader_type canvas_item;

// Red masks the pond. Green masks the waterfall.
uniform sampler2D water_mask : filter_linear, repeat_disable;
varying vec4 sprite_tint;

void vertex() {
	sprite_tint = COLOR;
}

void fragment() {
	vec2 water = texture(water_mask, UV).rg;
	if (max(water.r, water.g) > 0.001) {
		vec2 pixel = UV / TEXTURE_PIXEL_SIZE;
		float phase = TIME * TAU / 12.0;
		vec2 ripples = vec2(
			1.7 * sin(pixel.y * 0.17 - phase * 3.0)
				+ 0.75 * sin(pixel.x * 0.10 + pixel.y * 0.09 + phase * 2.0),
			0.76 * sin(pixel.x * 0.11 + pixel.y * 0.12 - phase * 3.0)
		);
		vec2 current = vec2(
			0.8 * sin(pixel.y * 0.18 - phase * 9.0),
			2.6 * sin(pixel.y * 0.18 - phase * 16.0)
				+ 1.2 * sin(pixel.x * 0.22 + pixel.y * 0.09 - phase * 11.0)
		);
		vec2 offset = (ripples * water.r + current * water.g) * TEXTURE_PIXEL_SIZE;
		vec4 moving = texture(TEXTURE, UV + offset);
		float shimmer = sin(pixel.x * 0.092 + pixel.y * 0.19 - phase * 3.0)
			* sin(pixel.y * 0.11 - pixel.x * 0.034 + phase * 2.0);
		float foam = sin(pixel.y * 0.24 - phase * 16.0 + pixel.x * 0.30);
		moving.rgb += vec3(0.023, 0.037, 0.052) * water.r * shimmer;
		moving.rgb *= 1.0 + 0.10 * water.g * foam;
		COLOR = moving * sprite_tint;
	}
}
