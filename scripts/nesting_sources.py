# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Sources that nest every expression form in every place of an expression, with the depth that specs/Language.md#source-nesting-limits
gives them. `test-syntax-roundtrip.py --nesting` compiles them with both ports, `compare-compiler-output.py --limits` with both CLIs.

A form is a text with one hole:

- `§` takes any expression.
- `‹` takes an operand; a form that is none stands there in parentheses, which add a level.
- `«` also takes the form itself as it stands, as in `- - c`.
- `°` is a `«` whose parentheses belong to the form and add no level.
- `¤` takes any expression but one whose start means something else there: a type name or a range.
- `†` takes any expression but one that starts with an entry in brackets, as in `[k: c]`, which would be a nested pattern.

`%` numbers the names a form binds, because a binding may not repeat one that is visible. The number behind the text says how many levels the
form adds to the expression in its hole."""

import random
import re

LIMIT = 32
SEED = 20270101

# Forms that are an operand as they stand.
OPERANDS = {
    "parentheses": ("(§)", 1),
    "list": ("[§]", 1), "list later": ("[1, §]", 1), "map": ("[k: §]", 1), "map later": ("[k: 1, l: §]", 1),
    "call": ("f(§)", 1), "call labeled": ("g(x: §)", 1), "call mixed": ("h(1, x: §)", 1),
    "message": ("Hit(x: §)", 1),
    "vector": (":Vector(x: §, y: 1)", 1), "vector later": (":Vector(x: 1, y: §)", 1), "cast constructor": (":Number(§)", 1),
    "record": (":R(v: §)", 1), "record data": (":Record('R', §)", 1), "date": (":Date(year: §, month: 1, day: 1)", 1),
    "range constructor": (":Range(from: 1, to: §)", 1), "series constructor": (":Series(kind: fibonacci, count: §)", 1),
    "series constructor short": (":Series(fibonacci, count: §)", 1),
    "message constructor": (":Message(Hit(x: §))", 2), "message constructor tags": (":Message(Hit(x: 1) with §)", 1),
    "message constructor later tag": (":Message(Hit(x: 1) with #a, §)", 1),
    "extension": (":m.f(§)", 1), "extension labeled": (":m.f(1, x: §)", 1),
    "store": ("@X(§)", 1), "store part": ("@P(1, §)", 1),
    "generated from": (":List[:select i% from ‹ to 2 => 1]", 2), "generated to": (":List[:select i% from 1 to ‹ => 1]", 2),
    "generated step": (":List[:select i% from 1 to 2 step ‹ => 1]", 2), "generated in": (":List[:select i% in ¤ => 1]", 1),
    "generated where": (":List[:select i% in b where § => 1]", 1), "generated value": (":List[:select i% in b => §]", 1),
    "member": ("‹.v", 1), "handle member": ("‹.@id", 1),
    "index": ("b[§]", 1), "index source": ("‹[0]", 1),
    "filter": ("b[:filter x% where §]", 1), "select": ("b[:select x% => §]", 1), "foreach": ("b[:foreach x% => §]", 1),
    "any": ("b[:any x% where §]", 1), "all": ("b[:all x% where §]", 1), "count": ("b[:count x% where §]", 1),
    "sum": ("b[:sum x% => §]", 1), "average": ("b[:average x% => §]", 1), "minimum": ("b[:min x% => §]", 1), "maximum": ("b[:max x% => §]", 1),
    "highest": ("b[:highest x% => §]", 1), "lowest": ("b[:lowest x% => §]", 1),
    "argmax": ("b[:argmax x% => §]", 1), "argmin": ("b[:argmin x% => §]", 1),
    "fold start": ("b[:fold s% be §, x% => 1]", 1), "fold": ("b[:fold s% be 1, x% => §]", 1), "reduce": ("b[:reduce s%, x% => §]", 1),
    "map key": ("b[:map x% by §]", 1), "map value": ("b[:map x% by 1 => §]", 1),
    "first": ("b[:first x% where §]", 1), "last": ("b[:last x% where §]", 1), "single": ("b[:single x% where §]", 1),
    "distinct": ("b[:distinct by x% => §]", 1), "group": ("b[:group by x% => §]", 1), "order": ("b[:order by x% => § ascending]", 1),
    "split": ("b[:split on §]", 1), "contains": ("b[:contains §]", 1), "contains all": ("b[:contains all §]", 1), "term": ("b[:term §]", 1),
    "has pair": ("b[:has pair of ‹]", 1), "has three": ("b[:has three of ‹]", 1), "take four": ("b[:take four of ‹]", 1),
    "has pattern": ("b[:has [k: †]]", 2), "has nested pattern": ("b[:has [l: 1, k: [k: †]]]", 3), "has pattern list": ("b[:has [k: [§]]]", 3),
    "has pattern map": ("b[:has [k: ([k: §])]]", 4), "has pattern list of maps": ("b[:has [k: [[k: §]]]]", 4),
    "has pattern later": ("b[:has [l: [], m: [:], n: ([:]), k: †]]", 2),
    "choose": ("b[:choose 1 x% where §]", 1), "choose weighted": ("b[:choose 1 weighted by x% => §]", 1),
    "cartesian": ("b[:cartesian §]", 1), "lockstep": ("b[:lockstep §]", 1), "zip selector": ("b[:zip b, §]", 1), "union selector": ("b[:union §]", 1),
    "intersect selector": ("b[:intersect §]", 1), "difference selector": ("b[:difference §]", 1),
    "cartesian list": ("[:cartesian §, b]", 1), "cartesian list later": ("[:cartesian b, §]", 1),
    "extension selector": ("b[:m.f(§)]", 2),
    "filter source": ("‹[:filter x% where true]", 1), "select source": ("‹[:select x% => 1]", 1), "reverse source": ("‹[:reverse]", 1),
    "keys source": ("‹[:keys]", 1), "count source": ("‹[:count]", 1), "sort source": ("‹[:sort ascending]", 1), "take source": ("‹[:take first 1]", 1),
    "drop source": ("‹[:drop last 1]", 1), "draw source": ("‹[:draw 1]", 1), "split source": ("‹[:split on ',']", 1), "has source": ("‹[:has [k: 1]]", 1),
    "cartesian source": ("‹[:cartesian b]", 1), "two steps source": ("‹[:reverse :first]", 2), "two steps": ("b[:reverse :filter x% where §]", 1),
    "first of two steps": ("b[:filter x% where § :count]", 2),
}

# Forms that stand as an operand only in parentheses.
OPERATIONS = {
    "negation": ("- «", 1), "not": ("not «", 1), "empty": ("empty «", 1), "parse": ("parse «", 1), "parse strict": ("parse strict «", 1),
    "type of": ("type of «", 1), "failure of": ("failure of «", 1), "failure details": ("failure details of «", 1),
    "fail": ("fail (§)", 2), "fail details": ("fail #a with «", 1), "fail choice": ("fail when ‹ then #a, otherwise #b", 2),
    "abs": ("abs °", 1), "abs parentheses": ("abs(§)", 1), "root": ("√°", 1), "root parentheses": ("sqrt(§)", 1),
    "round": ("round half even(§)", 1), "wrap": ("wrap degree °", 1), "intrinsic power": ("floor(§) ^ 2", 2), "intrinsic square": ("cbrt(§)²", 2),
    "atan2": ("atan2(§, 1)", 1), "hypot": ("hypot(1, §)", 1), "distance": ("distance(§, b)", 1), "distance squared": ("distance squared(b, §)", 1),
    "length squared": ("length squared(§)", 1), "angle": ("angle between(b, §)", 1), "normalize": ("normalize(§)", 1), "dot": ("dot(§, b)", 1),
    "cross": ("cross(b, §)", 1),
    "clamp": ("clamp « between 1 and 2", 1), "clamp minimum": ("clamp 1 between « and 2", 1), "clamp maximum": ("clamp 1 between 2 and «", 1),
    "min of": ("min of « and 2", 1), "max of": ("max of 1 and «", 1),
    "power": ("2 ^ «", 1), "power base": ("‹ ^ 2", 1), "square": ("‹²", 1), "implication": ("true -> «", 1), "implication condition": ("‹ -> true", 1),
    "not in left": ("« ∉ b", 2), "not in": ("1 ∉ ‹", 2), "has value": ("« has value", 1),
    "in values left": ("« in values of b", 1), "in values": ("1 in values of ‹", 1), "starts left": ("« starts with 'a'", 1), "starts": ("'a' starts with ‹", 1),
    "ends": ("'a' ends with ‹", 1),
    "cast": ("« as :Text", 1), "is numeric": ("« is numeric", 1), "is type": ("« is :Number", 1), "is not type": ("« is not :Number", 2), "is empty": ("« is empty", 1),
    "is nothing": ("« is nothing", 1), "is between value": ("« is between 1 and 2", 1), "is between minimum": ("1 is between ‹ and 2", 1),
    "is between maximum": ("1 is between 1 and ‹", 1), "is not between": ("1 is not between 1 and ‹", 2), "is at least": ("1 is at least ‹", 1),
    "is less than": ("1 is less than ‹", 1), "is or more": ("1 is (§) or more", 2), "is value": ("1 is (§)", 2), "is not value": ("1 is not (§)", 3),
    "is predicate": ("« is big", 1), "is extension": ("« is :m.f", 1), "is message": ("« is Hit", 1), "is signature": ("« is Hit(x, _)", 1),
    "extension operand": (":m.f °", 1), "extension of": (":m.f of « and 1", 1), "extension of later": (":m.f of 1 and «", 1), "extension label": (":m.f x: §", 1),
    "range from": ("from « to 2", 1), "range to": ("from 1 to «", 1), "range step": ("from 1 to 2 step §", 1),
    "random from": ("random from « to 2", 1), "random to": ("random 1 to «", 1), "seeded seed": ("random with § b", 1), "seeded": ("random with 1 (§)", 2),
    "choice value": ("‹ when true, otherwise 1", 1), "choice condition": ("1 when ‹, otherwise 2", 1), "choice later value": ("1 when true, ‹ when true, otherwise 2", 1),
    "choice later condition": ("1 when true, or 2 when ‹, otherwise 3", 1), "choice otherwise": ("1 when true, otherwise ‹", 1),
    "when condition": ("when ‹ then 1, otherwise 2", 1), "when value": ("when true then ‹, otherwise 2", 1),
    "when later condition": ("when true then 1, when ‹ then 2, otherwise 3", 1), "when otherwise": ("when true then 1, otherwise ‹", 1),
    "cancel": ("cancel «", 1), "subscribe": ("subscribe @X(§)", 2),
    "emit": ("emit Hit(x: §)", 2), "emit message": ("emit «", 1), "publish": ("publish Hit(x: §)", 2), "emit tag": ("emit Hit(x: 1) with «", 1),
    "emit later tag": ("emit Hit(x: 1) with #a, «", 1), "emit after": ("emit after § Hit(x: 1)", 1), "emit named": ("emit after 1s named « Hit(x: 1)", 1),
    "emit every": ("emit every 1s named « Hit(x: 1)", 1), "emit on": ("emit on change of « Hit(x: 1)", 1),
    "emit on named": ("emit on every change of @X named « Hit(x: 1)", 1),
}
for _name, _operator in {"sum": "+", "difference": "-", "product": "*", "quotient": "/", "div": "div", "mod": "mod", "rem": "rem", "equal": "=", "unequal": "<>", "less": "<",
                         "more": ">", "at most": "<=", "at least": ">=", "and": "and", "or": "or", "xor": "xor", "in": "in", "default": "default", "zip": "zip",
                         "join": "|", "meet": "&"}.items():
    OPERATIONS[_name + " left"] = (f"« {_operator} b", 1)
    OPERATIONS[_name + " right"] = (f"b {_operator} ‹", 1)

FORMS = {**OPERANDS, **OPERATIONS}

# The depth of what stands beside the hole, where it is more than one: a message with an argument, a pattern or the selector before it.
LEAST = {name: 2 for name in FORMS if name.startswith("message constructor") and name.endswith("tag") or name.startswith("emit ") and name != "emit message"}
LEAST.update({"message constructor tags": 2, "has pattern later": 2, "has source": 2, "two steps": 2})

# Places of an expression: the source around it and how many levels the place adds. The statements stand in a function, where `fail` and
# `return` are words; what may not stand there is for the validation, which both ports have to report alike.
STATEMENTS = {
    "let": ("let v be §", 0), "assembly operand": ("let v be asm { Move v, ¤ }", 0), "assembly statement": ("asm { let v; Move v, ¤ }", 0),
    "assembly message": ("asm { emit Hit(x: §) }", 1), "assembly tag": ("asm { emit Hit(x: 1) with § }", 0),
    "send": ("emit Hit(x: §)", 1), "later argument": ("publish Hit(x: 1, y: §)", 1), "sent value": ("emit (§)", 1),
    "tag": ("emit Hit(x: 1) with §", 0), "later tag": ("emit Hit(x: 1) with #a, §", 0), "delay": ("emit after § Hit(x: 1)", 1), "timer": ("emit every 1s named (§) Hit(x: 1)", 2),
    "delayed tag": ("emit after 1s Hit(x: 1) with (§)", 2), "watched": ("emit on change of @X(§) as w Hit(x: w)", 2), "delayed argument": ("emit after 1s Hit(x: §)", 2),
    "return": ("return §", 0), "fail": ("fail (§)", 1), "fail details": ("fail #a with §", 0), "try": ("try f(§) on failure { }", 1), "try let": ("try let v be § on failure { }", 0),
    "if": ("if § { }", 0), "if let": ("if let v be §; true { }", 0), "later condition": ("if true; § { }", 0), "for": ("for i in ¤ { }", 0), "for from": ("for i from (§) to 2 { }", 2),
    "for step": ("for i from 1 to 2 step § { }", 1), "second for": ("for i in b and j in ¤ { }", 0), "random": ("random with § { }", 0), "transaction key": ("transaction keyed by § { }", 0),
    "set": ("transaction { set @X(1).v to § }", 0), "add": ("transaction { add b[§] to @X(1).v }", 1), "subtract": ("transaction { subtract b[§] from @X(1).v }", 1),
    "scale": ("transaction { scale @X(1).v by § }", 0), "raise": ("transaction { raise @X(1).v to at least § }", 0), "append": ("transaction { append b[§] to @X(1).v }", 1),
    "path": ("transaction { set @X(§).v to 1 }", 2), "remove": ("transaction { remove @X(§) }", 1), "expression": ("f(§)", 1),
}
DECLARATIONS = {
    "function": ("function w(b, c) be §", 0), "function assembly": ("function w(b, c) be asm { Move c, ¤ }", 0), "predicate": ("predicate w(b, c) be §", 0),
    "field default": ("record :W as { b: :Number, c: :Number, v: :Number default (§) }", 1), "computed field": ("record :W as { a: :Number, b: :Number, v: :Number computed by § }", 0),
    "clamped field": ("record :W as { b: :Number, c: :Number, v: :Number clamped between 0 and (§) }", 1),
    "refused place": ("on changeRequest(b, c) for @X { refuse @X(1) at v[§] }", 0), "refused entry": ("on changeRequest(b, c) for @X { refuse b[§] at v }", 1),
}
# Bodies of statements, which count apart from expressions. An `else if` is an if in a body, as a second iteration is a loop in one.
BODIES = {
    "if": ("if b { § }", 1), "if line": ("if b\n§", 1), "else": ("if b { } else { § }", 1), "else if": ("if b { } else if c { § }", 2),
    "if let": ("if let v% be b { § }", 1), "for": ("for i% in b { § }", 1), "for and": ("for i% in b and j% in c { § }", 2),
    "for range": ("for i% from 1 to 2 { § }", 1), "random": ("random with 1 { § }", 1), "transaction": ("transaction { § }", 1),
    "try": ("try f(1) on failure { § }", 1), "try reason": ("try f(1) on failure as r% { § }", 1),
}
CONTAINERS = {**{name: ("function w(b, c) { " + text + " }", levels) for name, (text, levels) in STATEMENTS.items()}, **DECLARATIONS}
PREAMBLE = ("record :S as { v: :Number }\nrecord :R as { v: :Number default 0 }\nhandle @X of :S with id :Number integer between 1 and 10\n"
            "handle @P of :S keyed by @X with part :Number integer between 1 and 10\n"
            "function f(_ x) be x\nfunction g(x) be x\nfunction h(_ y, x) be x\npredicate big(_ x) be x > 1\n")


# Where no function runs, `fail` is a name and its forms are calls of another depth.
WITHOUT_FAIL = {"field default", "computed field", "clamped field", "refused place", "refused entry"}


# Forms that end with a list of tags.
TAGGED = {"emit tag", "emit later tag"}


def means_else(text):
    return text.startswith(("[", ":List[", "from "))


def means_pattern(text):
    return re.match(r"\[[a-z]+:", text) is not None


def nest(names, pad=0):
    """The expression of the forms, the outermost first, around the name c in `pad` parentheses, and its depth."""
    text, depth, inner = "(" * pad + "c" + ")" * pad, pad + 1, None
    for index, name in enumerate(reversed(names)):
        template, levels = FORMS[name]
        hole = next(character for character in template if character in "§‹«°¤†")
        operand = inner is None or inner in OPERANDS or hole in "«°" and inner == name
        # A list of tags would take what follows a comma.
        if inner in TAGGED and hole == "§":
            text, depth = f"({text})", depth + 1
        if hole == "°" and text.startswith(("(", "@")):
            operand = False
        if hole in "‹«°" and not operand or hole == "¤" and means_else(text) or hole == "†" and means_pattern(text):
            text, depth = f"({text})", depth + (hole != "°")
        text, depth = template.replace("%", str(index)).replace(hole, text), max(depth, LEAST.get(name, 1)) + levels
        inner = name
    return text, depth


def fit(names, depth):
    """The expression of as many of the forms, the innermost last, as have room in `depth`, padded to exactly that depth."""
    used = []
    for name in names:
        if nest([*used, name])[1] > depth:
            break
        used.append(name)
    pad = depth - nest(used)[1]
    # Beside a deeper sibling the first parentheses change nothing.
    return nest(used, next(extra for extra in (pad, pad + 1) if nest(used, extra)[1] == depth))[0]


def source(container, depth, names):
    """The source whose deepest expression, the container's own levels included, has this depth."""
    text, levels = CONTAINERS[container]
    if container in WITHOUT_FAIL:
        names = [name for name in names if not name.startswith("fail ") and name != "fail"]
    expression = fit(names, depth - levels)
    if "¤" in text and means_else(expression):
        expression = f"({fit(names, depth - levels - 1)})"
    return PREAMBLE + text.replace("§", expression).replace("¤", expression) + "\n"


def within(names, depth, text):
    """A statement in this depth of bodies, the innermost first."""
    index = 0
    while depth > 0:
        template, levels = BODIES[names[index % len(names)]]
        if levels > depth:
            template, levels = BODIES["if"]
        text, depth, index = template.replace("%", str(index)).replace("§", text), depth - levels, index + 1
    return text


def bodies(names, depth):
    """A function with a statement in this depth of bodies."""
    return PREAMBLE + f"function w(b, c) {{ {within(names, depth, 'f(c)')} }}\n"


def matrix(mixed):
    """(name, source, depth): every form nested in itself in every container, every form once around and once inside lists, every body in itself
    and seeded mixtures of forms and of bodies."""
    for container in CONTAINERS:
        for form in FORMS:
            for depth in range(LIMIT - 2, LIMIT + 3):
                yield f"{container}/{form}/{depth}", source(container, depth, [form] * LIMIT), depth
    rng = random.Random(SEED)
    for depth in range(LIMIT - 2, LIMIT + 3):
        for body in BODIES:
            yield f"body/{body}/{depth}", bodies([body], depth), depth
        for index in range(20):
            yield f"body/mixture {index}/{depth}", bodies([rng.choice(sorted(BODIES)) for _ in range(depth)], depth), depth
    for form in FORMS:
        for depth in (LIMIT, LIMIT + 1):
            yield f"let/{form} once/{depth}", source("let", depth, [form] + ["list"] * LIMIT), depth
            inner = nest([form])[1]
            yield f"let/{form} inside/{depth}", source("let", depth, ["list"] * (depth - inner) + [form]), depth
    for index in range(mixed):
        container, depth = rng.choice(sorted(CONTAINERS)), LIMIT + index % 2
        yield f"{container}/mixture {index}/{depth}", source(container, depth, [rng.choice(sorted(FORMS)) for _ in range(LIMIT)]), depth


# What a program needs beside a form nested in itself, whose type the validation would refuse: the form that stands between two of it.
BETWEEN = {"cancel": "index", "emit after": "index", "emit named": "index", "emit every": "index", "emit on": "index", "emit on named": "index",
           "seeded seed": "cast constructor"}
# Places that a handler does not have or that take no expression of this depth.
OTHER_PLACES = {"return", "fail", "fail details", "append"}
# What reads the rows of a combined collection: a compiler builds a row as a List only where something takes it whole.
ROW_READERS = ("filter x where true", "filter x where x", "count x where true", "select x => x", "select x => 1", "select x, y => y", "min x => x",
               "argmax x => x", "sum x => x", "sum x => 1", "average x, y => y", "map x by x", "map x by 1 => x", "group by x => 1", "distinct by x => x", "order by x => x ascending", "first x where true")


def program():
    """A program that compiles, at the limits: every form nested in itself, every place of a statement and every body around the deepest
    expression. Readers of the rows of a combined collection join. Left out are extensions, which need a declaration, and the constant operands of a series and of an assembly instruction."""
    routines = []
    for form in FORMS:
        if "extension" in form or "series" in form:
            continue
        expression = fit([BETWEEN.get(form, form), form] * LIMIT, LIMIT)
        if form.startswith("fail ") or form == "fail":
            routines.append(f"function r{len(routines)}(b, c) be {expression}")
        else:
            routines.append(f"on H{len(routines)}(b, c) {{\n  let v be {expression}\n  emit Out(v: v)\n}}")
    for name, (text, levels) in STATEMENTS.items():
        if name.startswith("assembly"):
            continue
        expression = fit(["cast constructor" if name == "random" else "call"] * LIMIT, LIMIT - levels)
        head = f"function r{len(routines)}" if name in OTHER_PLACES else f"on H{len(routines)}"
        if name != "append":
            routines.append(f"{head}(b, c) {{\n  {text.replace('§', expression).replace('¤', expression)}\n}}")
    for name in BODIES:
        if name != "transaction":
            routines.append(f"on H{len(routines)}(b, c) {{ {within([name], LIMIT, fit(['call'] * LIMIT, LIMIT))} }}")
    for reader in ROW_READERS:
        for prefix in ("", "[:filter x where true]", "[:select x => x]"):
            routines.append(f"function r{len(routines)}(b, c) be c[:cartesian b]{prefix}[:{reader}]")
    return PREAMBLE + "\n".join(routines) + "\n"
