# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""Help while writing: the questions of an editing case at places of its texts and the observed answers
(specs/Conformance/MarkdownFormat.md#editing)."""
from core.corpus import InvalidDocument, closed

ASKS = ('completion', 'hover', 'definition', 'uses')
TEXT_FIELDS = ('text', 'type', 'owner', 'comment')
ITEM_FIELDS = {'inserts': 'insert', 'snippets': 'snippet', 'details': 'detail', 'kinds': 'kind'}
KINDS = {'keyword', 'variable', 'constant', 'function', 'predicate', 'message', 'label', 'field', 'type', 'handle', 'tag', 'module', 'extension', 'set'}
EXPECTED = {
    'completion': {'replaces', 'items', 'first', 'has', 'lacks', *ITEM_FIELDS},
    'hover': {'none', *TEXT_FIELDS},
    'definition': {'places'},
    'uses': {'places'},
}


def utf16(text):
    return len(text.encode('utf-16-le')) // 2


def texts(raw, label):
    if not isinstance(raw, list) or any(not isinstance(text, str) or not text for text in raw):
        raise InvalidDocument(label + ' are a list of text')
    return raw


def named_texts(case):
    """Every text of a case by its name, as the adapter names it."""
    found = {}
    entries = [(source['name'], source['text']) for source in case.sources]
    entries += [(f'schemas-{index + 1}.gess', text) for index, text in enumerate(case.metadata.get('schemas', []))]
    entries += [(document['name'], document['text']) for document in case.metadata['editing'].get('documents', [])]
    for name, text in entries:
        if name in found:
            raise InvalidDocument('Two texts have the name ' + name)
        found[name] = text
    return found


def question(raw, all_texts):
    closed(raw, {*ASKS, 'in'}, 'editing question')
    asks = [name for name in ASKS if name in raw]
    if len(asks) != 1:
        raise InvalidDocument('A question asks for one of ' + ', '.join(ASKS))
    extract = raw[asks[0]]
    if not isinstance(extract, str) or extract.count('|') != 1:
        raise InvalidDocument('A place is an extract of a text with one |')
    source = raw.get('in', next(iter(all_texts)))
    if source not in all_texts:
        raise InvalidDocument('Unknown text: ' + str(source))
    before, after = extract.split('|')
    text = all_texts[source]
    if before + after == '' or text.count(before + after) != 1:
        raise InvalidDocument('The extract of a place stands exactly once in its text: ' + extract)
    return {'ask': asks[0], 'source': source, 'offset': utf16(text[:text.index(before + after) + len(before)])}


def expected_answer(raw, ask):
    if not isinstance(raw, dict) or not raw:
        raise InvalidDocument('An answer is a mapping')
    closed(raw, EXPECTED[ask], ask + ' answer')
    for name in ('items', 'first', 'has', 'lacks', 'places'):
        if name in raw:
            texts(raw[name], name)
    for name in ('replaces', *TEXT_FIELDS):
        if name in raw and not isinstance(raw[name], str):
            raise InvalidDocument(name + ' is text')
    for name in ITEM_FIELDS:
        if name in raw and (not isinstance(raw[name], dict) or any(not isinstance(text, str) for text in raw[name].values())):
            raise InvalidDocument(name + ' are texts by label')
    if 'none' in raw and raw != {'none': True}:
        raise InvalidDocument('none is true and stands alone')


def prepare(case):
    if case.steps or case.assembler is not None:
        raise InvalidDocument('An editing case cannot contain Steps or assembler')
    raw = case.metadata.get('editing')
    closed(raw, {'documents', 'questions'}, 'editing input')
    documents = raw.get('documents', [])
    if not isinstance(documents, list):
        raise InvalidDocument('Documents are a list')
    for document in documents:
        closed(document, {'name', 'text'}, 'editing document')
        if set(document) != {'name', 'text'}:
            raise InvalidDocument('A document has a name and a text')
        texts(list(document.values()), 'The name and the text of a document')
    all_texts = named_texts(case)
    questions = raw.get('questions')
    if not isinstance(questions, list) or not questions or not all_texts:
        raise InvalidDocument('An editing case asks at least one question about a text')
    asked = [question(item, all_texts) for item in questions]
    closed(case.expected, {'gesBlock', 'answers'}, 'editing expectation')
    answers = case.expected.get('answers')
    if not isinstance(answers, list) or len(answers) != len(asked):
        raise InvalidDocument('Every question has one answer')
    for item, answer in zip(asked, answers):
        expected_answer(answer, item['ask'])
    return {'documents': [dict(document) for document in documents], 'questions': asked}


def observed_answer(raw, ask):
    if ask == 'completion':
        closed(raw, {'replaces', 'items'}, 'observed completion')
        if not isinstance(raw.get('replaces'), str) or not isinstance(raw.get('items'), list):
            raise InvalidDocument('Invalid observed completion')
        for item in raw['items']:
            closed(item, {'label', *ITEM_FIELDS.values()}, 'observed item')
            if any(not isinstance(item.get(name), str) for name in ('label', 'insert', 'kind')) or item['kind'] not in KINDS:
                raise InvalidDocument('Invalid observed item')
            if any(name in item and item[name] is not None and not isinstance(item[name], str) for name in ('snippet', 'detail')):
                raise InvalidDocument('Invalid observed item')
    elif ask == 'hover':
        if raw is not None:
            closed(raw, set(TEXT_FIELDS), 'observed hover')
            if not isinstance(raw.get('text'), str) or any(raw.get(name) is not None and not isinstance(raw[name], str) for name in TEXT_FIELDS):
                raise InvalidDocument('Invalid observed hover')
    elif not isinstance(raw, list) or any(not isinstance(place, str) for place in raw):
        raise InvalidDocument('Invalid observed places')


def difference(expected, actual, ask):
    """What an answer has else than expected, or None."""
    if ask == 'hover':
        if expected.get('none') is True:
            return None if actual is None else actual
        return None if actual is not None and all(actual.get(name) == text for name, text in expected.items()) else {'hover': actual}
    if ask != 'completion':
        return None if list(expected['places']) == actual else {'places': actual}
    labels = [item['label'] for item in actual['items']]
    by_label = {item['label']: item for item in actual['items']}
    wrong = {}
    if 'replaces' in expected and expected['replaces'] != actual['replaces']:
        wrong['replaces'] = actual['replaces']
    if 'items' in expected and list(expected['items']) != labels:
        wrong['items'] = labels
    if 'first' in expected and list(expected['first']) != labels[:len(expected['first'])]:
        wrong['first'] = labels[:len(expected['first'])]
    if missing := [label for label in expected.get('has', []) if label not in by_label]:
        wrong['has'] = {'missing': missing}
    if offered := [label for label in expected.get('lacks', []) if label in by_label]:
        wrong['lacks'] = {'offered': offered}
    for field, name in ITEM_FIELDS.items():
        for label, text in expected.get(field, {}).items():
            if by_label.get(label, {}).get(name) != text:
                wrong.setdefault(field, {})[label] = by_label.get(label, {}).get(name)
    if len(by_label) != len(labels):
        wrong['twice'] = sorted({label for label in labels if labels.count(label) > 1})
    return wrong or None


def compare(case, observed):
    closed(observed, {'status', 'detail', 'answers'}, 'editing observation')
    if observed.get('status') == 'error':
        if set(observed) - {'status', 'detail'} or not isinstance(observed.get('detail', ''), str):
            raise InvalidDocument('Invalid editing error observation')
        return 'error', []
    asked = prepare(case)['questions']
    answers = observed.get('answers')
    if observed.get('status') != 'ok' or set(observed) != {'status', 'answers'} or not isinstance(answers, list) or len(answers) != len(asked):
        raise InvalidDocument('Invalid editing observation')
    differences = []
    for index, (item, expected, actual) in enumerate(zip(asked, case.expected['answers'], answers)):
        observed_answer(actual, item['ask'])
        if (wrong := difference(expected, actual, item['ask'])) is not None:
            differences.append({'path': f'/answers/{index}', 'expected': expected, 'actual': wrong})
    return ('failed', differences) if differences else ('passed', [])
