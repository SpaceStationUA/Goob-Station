// SPDX-License-Identifier: AGPL-3.0-or-later
#[no_mangle]
pub unsafe extern "C" fn heat_rust(m: *const f32, h: *const f32, out: *mut f32, n: i32) {
    let h = &*(h as *const [f32;16]);
    for i in 0..(n as usize) {
        let m = &*(m.add(i*16) as *const [f32;16]);
        let mut v = [0.0f32;4];
        for k in 0..16 { v[k%4] += m[k] * h[k]; }
        *out.add(i) = ((v[3]+v[2])+(v[1]+v[0])).max(0.0003);
    }
}
