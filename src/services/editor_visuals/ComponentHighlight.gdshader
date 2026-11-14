shader_type spatial;
render_mode skip_vertex_transform, unshaded, cull_disabled, fog_disabled;

uniform bool preserve_y_axis = false;

float pixel_radius_to_view_radius(
	float clip_w,
	float pixels_per_view_unit,
	float pixel_radius
) {
	return (
		pixel_radius
		* max(abs(clip_w), 0.000001)
		/ max(pixels_per_view_unit, 0.000001)
	);
}

void vertex() {
	vec3 origin_view = (MODELVIEW_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).xyz;
	float pixel_radius = INSTANCE_CUSTOM.x;
	float pixels_per_view_unit = abs(PROJECTION_MATRIX[1][1]) * VIEWPORT_SIZE.y * 0.5;

	if (preserve_y_axis) {
		vec3 axial_view = (MODELVIEW_MATRIX * vec4(0.0, VERTEX.y, 0.0, 1.0)).xyz;
		vec3 radial_view = (MODELVIEW_MATRIX * vec4(VERTEX.x, 0.0, VERTEX.z, 0.0)).xyz;
		float clip_w = (PROJECTION_MATRIX * vec4(axial_view, 1.0)).w;
		VERTEX = axial_view + radial_view * pixel_radius_to_view_radius(
			clip_w,
			pixels_per_view_unit,
			pixel_radius
		);
	} else {
		vec3 offset_view = (MODELVIEW_MATRIX * vec4(VERTEX, 0.0)).xyz;
		float clip_w = (PROJECTION_MATRIX * vec4(origin_view, 1.0)).w;
		VERTEX = origin_view + offset_view * pixel_radius_to_view_radius(
			clip_w,
			pixels_per_view_unit,
			pixel_radius
		);
	}
}

void fragment() {
	ALBEDO = COLOR.rgb;
	ALPHA = COLOR.a;
}
