// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The geometry values that generated schema code holds (specs/Schemas.md#geometry): immutable points, vectors, boxes,
// discs and polygons without a unit, as C# and Swift GesPoint, GesVector, GesBox, GesDisc and GesPoly.

/** A displacement in space without a unit; a 2D vector has `z` 0. Immutable. */
export class GesVector {
    /** The x component. */
    readonly x: number;
    /** The y component. */
    readonly y: number;
    /** The z component, 0 in the plane. */
    readonly z: number;

    /** Creates a vector; the components default to 0. */
    constructor(x = 0, y = 0, z = 0) {
        this.x = x;
        this.y = y;
        this.z = z;
    }

    /** Whether every component is finite. */
    get isFinite(): boolean {
        return Number.isFinite(this.x) && Number.isFinite(this.y) && Number.isFinite(this.z);
    }

    /** The length, the square root of the sum of the squared components. */
    get length(): number {
        return Math.sqrt(this.x * this.x + this.y * this.y + this.z * this.z);
    }

    /** Whether another vector has the same components; 0 and -0 are alike, NaN never. */
    equals(other: GesVector): boolean {
        return this.x === other.x && this.y === other.y && this.z === other.z;
    }

    /** The components, for diagnostics. */
    toString(): string {
        return ":Vector(x: " + this.x + ", y: " + this.y + ", z: " + this.z + ")";
    }
}

/** A position in space without a unit; a 2D point has `z` 0. Immutable. */
export class GesPoint {
    /** The x coordinate. */
    readonly x: number;
    /** The y coordinate. */
    readonly y: number;
    /** The z coordinate, 0 in the plane. */
    readonly z: number;

    /** Creates a point; the coordinates default to 0. */
    constructor(x = 0, y = 0, z = 0) {
        this.x = x;
        this.y = y;
        this.z = z;
    }

    /** Whether every coordinate is finite. */
    get isFinite(): boolean {
        return Number.isFinite(this.x) && Number.isFinite(this.y) && Number.isFinite(this.z);
    }

    /** Whether another point has the same coordinates; 0 and -0 are alike, NaN never. */
    equals(other: GesPoint): boolean {
        return this.x === other.x && this.y === other.y && this.z === other.z;
    }

    /** The coordinates, for diagnostics. */
    toString(): string {
        return ":Point(x: " + this.x + ", y: " + this.y + ", z: " + this.z + ")";
    }
}

/**
 * An axis-aligned box between two corners, without a unit. Creating one orders its corners, so `min` is never above `max`
 * on an axis; a 2D box has `z` 0 on both. Immutable.
 */
export class GesBox {
    /** The corner with the smallest components. */
    readonly min: GesPoint;
    /** The corner with the largest components. */
    readonly max: GesPoint;

    /** Creates the box between two opposite corners, in any order. */
    constructor(corner: GesPoint = new GesPoint(), opposite: GesPoint = new GesPoint()) {
        this.min = new GesPoint(lower(corner.x, opposite.x), lower(corner.y, opposite.y), lower(corner.z, opposite.z));
        this.max = new GesPoint(upper(corner.x, opposite.x), upper(corner.y, opposite.y), upper(corner.z, opposite.z));
    }

    /** Whether both corners lie in the plane z = 0. */
    get is2D(): boolean {
        return this.min.z === 0 && this.max.z === 0;
    }

    /** Whether another box has the same corners. */
    equals(other: GesBox): boolean {
        return this.min.equals(other.min) && this.max.equals(other.max);
    }

    /** The corners, for diagnostics. */
    toString(): string {
        return ":Box(min: " + this.min.toString() + ", max: " + this.max.toString() + ")";
    }
}

/**
 * A filled circle in the plane z = 0, without a unit: a centre and a radius. Creating one takes the radius's magnitude.
 * Immutable.
 */
export class GesDisc {
    /** The centre. */
    readonly center: GesPoint;
    /** The radius, never negative. */
    readonly radius: number;

    /** Creates the disc with a centre and a radius; a negative radius counts as its magnitude. */
    constructor(center: GesPoint = new GesPoint(), radius = 0) {
        this.center = center;
        this.radius = Math.abs(radius);
    }

    /** Whether the centre is finite and lies in the plane z = 0 and the radius is finite. */
    get isValid(): boolean {
        return this.center.isFinite && this.center.z === 0 && Number.isFinite(this.radius);
    }

    /** Whether another disc has the same centre and radius. */
    equals(other: GesDisc): boolean {
        return this.center.equals(other.center) && this.radius === other.radius;
    }

    /** The centre and the radius, for diagnostics. */
    toString(): string {
        return ":Disc(center: " + this.center.toString() + ", radius: " + this.radius + ")";
    }
}

/**
 * A closed polygon in the plane z = 0, without a unit: its points in order, the last connecting to the first. It is valid
 * with at least three finite points in the plane, no edge of zero length, no two edges that cross or overlap, and an
 * area other than zero. Immutable.
 */
export class GesPoly {
    /** The points in order. */
    readonly points: readonly GesPoint[];
    /** Whether the polygon is a valid simple polygon with an area. */
    readonly isValid: boolean;

    /** Creates a polygon from its points; validity is checked once. */
    constructor(points: readonly GesPoint[]) {
        this.points = Object.freeze([...points]);
        this.isValid = valid(this.points);
    }

    /** Whether another polygon has the same points in the same order. */
    equals(other: GesPoly): boolean {
        if (this.points.length !== other.points.length) return false;
        return this.points.every((point, index) => point.equals(other.points[index]!));
    }

    /** The points, for diagnostics. */
    toString(): string {
        return ":Poly(points: [" + this.points.map((point) => point.toString()).join(", ") + "])";
    }
}

// Written out rather than Math.min and Math.max, so that every port treats NaN alike.
function lower(a: number, b: number): number {
    return b < a ? b : a;
}

function upper(a: number, b: number): number {
    return b > a ? b : a;
}

function signedArea(points: readonly GesPoint[]): number {
    let twice = 0;
    for (let index = 0; index < points.length; index++) {
        const a = points[index]!;
        const b = points[(index + 1) % points.length]!;
        twice += a.x * b.y - b.x * a.y;
    }
    return twice * 0.5;
}

function valid(points: readonly GesPoint[]): boolean {
    const count = points.length;
    if (count < 3) return false;
    for (const point of points) if (!point.isFinite || point.z !== 0) return false;
    for (let index = 0; index < count; index++) if (points[index]!.equals(points[(index + 1) % count]!)) return false;
    for (let first = 0; first < count; first++) {
        const a = points[first]!;
        const b = points[(first + 1) % count]!;
        for (let second = first + 1; second < count; second++) {
            const c = points[second]!;
            const d = points[(second + 1) % count]!;
            if (second === first + 1) {
                // Neighbours share b; they must not fold back over each other.
                if (orientation(a, b, d) === 0 && dot(a, b, d, b) > 0) return false;
            } else if (first === 0 && second === count - 1) {
                // The closing edge shares a with the first edge.
                if (orientation(c, a, b) === 0 && dot(c, a, b, a) > 0) return false;
            } else if (segmentsIntersect(a, b, c, d)) {
                return false;
            }
        }
    }
    return signedArea(points) !== 0;
}

// The dot product of a - b and c - d in the plane.
function dot(a: GesPoint, b: GesPoint, c: GesPoint, d: GesPoint): number {
    return (a.x - b.x) * (c.x - d.x) + (a.y - b.y) * (c.y - d.y);
}

// The sign of the turn from a over b to c: positive counterclockwise, negative clockwise, zero when collinear.
function orientation(a: GesPoint, b: GesPoint, c: GesPoint): number {
    const turn = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
    return turn > 0 ? 1 : turn < 0 ? -1 : 0;
}

// Whether c lies on the closed segment from a to b.
function onSegment(a: GesPoint, b: GesPoint, c: GesPoint): boolean {
    return orientation(a, b, c) === 0 && lower(a.x, b.x) <= c.x && c.x <= upper(a.x, b.x) && lower(a.y, b.y) <= c.y && c.y <= upper(a.y, b.y);
}

// Whether the closed segments ab and cd share a point.
function segmentsIntersect(a: GesPoint, b: GesPoint, c: GesPoint, d: GesPoint): boolean {
    const o1 = orientation(a, b, c);
    const o2 = orientation(a, b, d);
    const o3 = orientation(c, d, a);
    const o4 = orientation(c, d, b);
    if (o1 !== o2 && o3 !== o4) return true;
    return (o1 === 0 && onSegment(a, b, c)) || (o2 === 0 && onSegment(a, b, d)) || (o3 === 0 && onSegment(c, d, a)) || (o4 === 0 && onSegment(c, d, b));
}
