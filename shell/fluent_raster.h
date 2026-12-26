// rc-shell.dll - fills a Fluent icon outline (shell/fluent_icons.h) into an alpha mask, with 4 x 4 antialiasing.
// No Windows calls here, so it can be checked anywhere.
#pragma once
#include <vector>
#include <cmath>
#include <algorithm>

struct RasterEdge { float x0, y0, x1, y1; int dir; };

// Turns the icon's commands into straight edges (curves split into short lines), scaled from the grid to `size` pixels.
static void FluentEdges(const float* c, float grid, int size, std::vector<RasterEdge>& edges)
{
    const float k = size / grid;
    float sx = 0, sy = 0, x = 0, y = 0;
    auto add = [&](float ax, float ay, float bx, float by)
    {
        if (ay == by) return;
        if (ay < by) edges.push_back({ ax, ay, bx, by, 1 }); else edges.push_back({ bx, by, ax, ay, -1 });
    };
    for (;;)
    {
        int op = (int)*c++;
        if (op == 4) break;
        if (op == 0) { if (x != sx || y != sy) add(x, y, sx, sy); x = sx = c[0] * k; y = sy = c[1] * k; c += 2; }
        else if (op == 1) { float nx = c[0] * k, ny = c[1] * k; add(x, y, nx, ny); x = nx; y = ny; c += 2; }
        else if (op == 2)
        {
            float x1 = c[0] * k, y1 = c[1] * k, x2 = c[2] * k, y2 = c[3] * k, x3 = c[4] * k, y3 = c[5] * k;
            float px = x, py = y;
            const int n = 12;
            for (int i = 1; i <= n; i++)
            {
                float t = (float)i / n, u = 1 - t;
                float nx = u * u * u * x + 3 * u * u * t * x1 + 3 * u * t * t * x2 + t * t * t * x3;
                float ny = u * u * u * y + 3 * u * u * t * y1 + 3 * u * t * t * y2 + t * t * t * y3;
                add(px, py, nx, ny); px = nx; py = ny;
            }
            x = x3; y = y3; c += 6;
        }
        else if (op == 3) { add(x, y, sx, sy); x = sx; y = sy; }
    }
    if (x != sx || y != sy) add(x, y, sx, sy);
}

// Coverage 0..1 for each pixel of a size x size square (nonzero winding, 4 x 4 samples per pixel).
static std::vector<float> FluentMask(const float* commands, float grid, int size)
{
    std::vector<RasterEdge> edges;
    FluentEdges(commands, grid, size, edges);
    std::vector<float> mask(size * size, 0.0f);
    const int ss = 4;
    std::vector<std::pair<float, int>> hits;
    for (int row = 0; row < size * ss; row++)
    {
        float sy = (row + 0.5f) / ss;
        hits.clear();
        for (const RasterEdge& e : edges)
            if (sy >= e.y0 && sy < e.y1) hits.push_back({ e.x0 + (sy - e.y0) * (e.x1 - e.x0) / (e.y1 - e.y0), e.dir });
        if (hits.empty()) continue;
        std::sort(hits.begin(), hits.end());
        int py = row / ss, wind = 0;
        for (size_t i = 0; i + 1 < hits.size(); i++)
        {
            wind += hits[i].second;
            if (wind == 0) continue;
            float a = hits[i].first, b = hits[i + 1].first;
            for (int col = (std::max)(0, (int)std::ceil(a * ss - 0.5f)); col < size * ss && (col + 0.5f) / ss < b; col++)
                mask[py * size + col / ss] += 1.0f / (ss * ss);
        }
    }
    for (float& v : mask) v = (std::min)(1.0f, v);
    return mask;
}
