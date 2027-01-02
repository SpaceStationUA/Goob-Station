// SPDX-License-Identifier: AGPL-3.0-or-later
export void heat_ispc(uniform float m[], uniform float h[], uniform float output[], uniform int n)
{
    for (uniform int i = 0; i < n; ++i)
    {
        float a = 0.f;
        for (uniform int k=0;k<16;k+=4)
        {
            int g = programIndex + k;
            a = a + m[i*16+g] * h[g];
        }
        uniform float v = (extract(a,3) + extract(a,2)) + (extract(a,1) + extract(a,0));
        output[i] = max(v, 0.0003f);
    }
}
