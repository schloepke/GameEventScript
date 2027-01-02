# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""The layout of a script, schema or document that the formatter writes, and the errors for which it writes none
(specs/Conformance/MarkdownFormat.md#formatting)."""
from core.corpus import InvalidDocument, closed

LANGUAGES = ('ges', 'gess', 'gesd')
NUMBERS = ('indentSize', 'tabWidth', 'maxLineLength')
WORDS = {'indentStyle': ('space', 'tab'), 'endOfLine': ('lf', 'crlf', 'cr')}


def settings(raw):
    closed(raw, {*NUMBERS, *WORDS, 'insertFinalNewline'}, 'formatting options')
    for name, value in raw.items():
        if name in NUMBERS and (type(value) is not int or not 0 < value < 2**31):
            raise InvalidDocument(name + ' is a positive number')
        if name in WORDS and value not in WORDS[name]:
            raise InvalidDocument(name + ' is one of ' + ', '.join(WORDS[name]))
    if type(raw.get('insertFinalNewline', True)) is not bool:
        raise InvalidDocument('insertFinalNewline is true or false')
    return {name: raw.get(name) for name in (*WORDS, *NUMBERS, 'insertFinalNewline')}


def texts(case):
    """The text before, and the one after or None for errors."""
    raw = case.metadata['formatting']
    sources = [source['text'] + '\n' for source in case.sources]
    if 'text' in raw:
        if sources or not isinstance(raw['text'], str):
            raise InvalidDocument('A formatting case has a text or source blocks')
        sources = [raw['text']]
    closed(case.expected, {'gesBlock', 'formatted', 'errors'}, 'formatting expectation')
    formatted, errors = case.expected.get('formatted'), case.expected.get('errors')
    if ('formatted' in case.expected) == ('errors' in case.expected):
        raise InvalidDocument('A formatting case expects formatted or errors')
    if len(sources) != (2 if formatted is True else 1):
        raise InvalidDocument('A formatting case has the text before, and behind it the one after if formatted is true')
    if errors is not None:
        if not isinstance(errors, list) or not errors:
            raise InvalidDocument('The errors of a text are a list')
        for error in errors:
            error_place(error)
        return sources[0], None
    if type(formatted) is not bool and not isinstance(formatted, str):
        raise InvalidDocument('formatted is true, false or a text')
    after = formatted if isinstance(formatted, str) else sources[-1]
    if formatted is True and sources[0] == after:
        raise InvalidDocument('Both texts are the same')
    return sources[0], after


def error_place(error):
    closed(error, {'code', 'line', 'column'}, 'formatting error')
    if not isinstance(error.get('code'), str) or any(type(error.get(name)) is not int or error[name] < 1 for name in ('line', 'column')):
        raise InvalidDocument('An error has a code, a line and a column')


def prepare(case):
    if case.steps or case.assembler is not None:
        raise InvalidDocument('A formatting case cannot contain Steps or assembler')
    raw = case.metadata.get('formatting')
    closed(raw, {'language', 'options', 'text'}, 'formatting input')
    if raw.get('language') not in LANGUAGES:
        raise InvalidDocument('A language is one of ' + ', '.join(LANGUAGES))
    before, after = texts(case)
    # A formatted text stays as it is, which needs no case of its own.
    return {'language': raw['language'], 'options': settings(raw.get('options', {})), 'texts': [before] if after is None or after == before else [before, after]}


def compare(case, observed):
    closed(observed, {'status', 'detail', 'results'}, 'formatting observation')
    if observed.get('status') == 'error':
        if set(observed) - {'status', 'detail'} or not isinstance(observed.get('detail', ''), str):
            raise InvalidDocument('Invalid formatting error observation')
        return 'error', []
    sent, results = prepare(case)['texts'], observed.get('results')
    if observed.get('status') != 'ok' or set(observed) != {'status', 'results'} or not isinstance(results, list) or len(results) != len(sent):
        raise InvalidDocument('Invalid formatting observation')
    for result in results:
        closed(result, {'text', 'errors'}, 'formatting result')
        if len(result) != 1 or 'text' in result and not isinstance(result['text'], str) or 'errors' in result and not isinstance(result['errors'], list):
            raise InvalidDocument('Invalid formatting result')
        for error in result.get('errors', []):
            error_place(error)
    _, after = texts(case)
    expected = {'text': after} if after is not None else {'errors': [dict(error) for error in case.expected['errors']]}
    differences = [{'path': f'/results/{index}', 'expected': expected, 'actual': result} for index, result in enumerate(results) if result != expected]
    return ('failed', differences) if differences else ('passed', [])
