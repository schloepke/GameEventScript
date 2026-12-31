// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

namespace GameEventScript.Compiler;

// Written from implementation/schemas/library by GesSchemaLibraryTests with GES_UPDATE_BUILTIN_SCHEMAS=1. Do not edit.
internal static partial class GesSchemaLibrary
{
    private const string GeometryText =
        """
        // Copyright 2026 Stephan Schlöpke
        // SPDX-License-Identifier: Apache-2.0
        // The standard geometry library (specs/PublicApi.md#geometry-library), which every compiler ships: `import ges.geometry`. All
        // lengths of one value and one call share one unit, or have none. With another unit, or a polygon or disc that is not valid,
        // a constructor or function gives nothing.
        module ges.geometry

        // Two opposite corners in any order, or a center and a size. `lower` and `upper` are the ordered corners.
        external :Box as {
          lower: :Point(unit)
          upper: :Point(unit)
          center: :Point(unit)
          size: :Vector(unit)
          constructor (lower, upper)
          constructor (center, size)
        }

        // A polygon, its points in order around it.
        external :Poly as {
          points: :List(:Point(unit))
          constructor (points)
        }

        // A disc; without a center it lies around the origin.
        external :Disc as {
          center: :Point(unit)
          radius: :Quantity(unit)
          constructor (center, radius)
          constructor (radius)
        }

        extension :geometry {
          function size(_ box: :Box(unit)) → :Vector(unit) optional
          function center(_ shape: :Box(unit) | :Disc(unit)) → :Point(unit) optional
          // The smallest box around the shape.
          function bounds(_ shape: :Box(unit) | :Poly(unit) | :Disc(unit)) → :Box(unit) optional
          // Without a unit; negative for a polygon whose points run clockwise.
          function area(_ shape: :Poly(unit) | :Disc(unit)) → :Number optional
          function centroid(_ poly: :Poly(unit)) → :Point(unit) optional
          function contains(_ shape: :Box(unit) | :Poly(unit) | :Disc(unit), _ point: :Point(unit)) → :Boolean optional
          function intersects(_ a: :Box(unit) | :Poly(unit) | :Disc(unit), _ b: :Box(unit) | :Poly(unit) | :Disc(unit)) → :Boolean optional
          // The smallest box around both.
          function union(_ a: :Box(unit), _ b: :Box(unit)) → :Box(unit) optional
          // The shape with every side moved inwards.
          function inset(_ shape: :Box(unit) | :Disc(unit), by: :Quantity(unit)) → :Box(unit) | :Disc(unit) optional
          // The point of the shape nearest to a point.
          function nearest(_ shape: :Box(unit) | :Disc(unit), _ point: :Point(unit)) → :Point(unit) optional
          function distance(_ shape: :Poly(unit) | :Disc(unit), _ point: :Point(unit)) → :Quantity(unit) optional
        }

        """;

    private const string HostText =
        """
        // Copyright 2026 Stephan Schlöpke
        // SPDX-License-Identifier: Apache-2.0
        // The standard host library (specs/Language.md#standard-host-library), which every compiler ships: `import ges.host`.
        module ges.host

        // What the host's own storage holds, in logical bytes, read once per call. Without a limit `free` and `limit` are nothing.
        external :HostStorage as {
          free: :Number integer optional
          bytes: :Number integer
          limit: :Number integer optional
        }

        extension :host {
          function storage() → :HostStorage
          // The host's wall clock, the same for every call while one message is handled; nothing outside the years 0001 to 9999.
          function now() → :Instant optional
        }

        """;
}
