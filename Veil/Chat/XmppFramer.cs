using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Veil.Chat;

internal enum XmppUnitKind
{
    /// <summary>Text between stanzas, normally whitespace keep-alives.</summary>
    Text,

    /// <summary>Stream-level markup: &lt;?xml?&gt;, &lt;stream:stream&gt;, &lt;/stream:stream&gt;.</summary>
    Markup,

    /// <summary>A complete top-level element such as &lt;presence&gt;, &lt;message&gt; or &lt;iq&gt;.</summary>
    Stanza
}

internal sealed class XmppUnit
{
    private string? _text;

    public XmppUnit(XmppUnitKind kind, byte[] bytes, string? name)
    {
        Kind = kind;
        Bytes = bytes;
        Name = name;
    }

    public XmppUnitKind Kind { get; }
    public byte[] Bytes { get; }

    /// <summary>Root element name for stanzas and stream markup.</summary>
    public string? Name { get; }

    public string Text => _text ??= Encoding.UTF8.GetString(Bytes);
}

/// <summary>
///     Cuts a raw XMPP byte stream into whole units. TCP hands us arbitrary chunks: one read can hold
///     half a stanza, several stanzas, or end in the middle of a multi-byte character. Everything
///     downstream only ever sees complete stanzas, so they can be parsed and rewritten safely.
///     It works on bytes: every XML syntax character is ASCII, and UTF-8 never uses ASCII bytes
///     inside a multi-byte character.
/// </summary>
internal sealed class XmppFramer
{
    private const int MaxPendingBytes = 16 * 1024 * 1024;
    private static readonly byte[] CDataMarker = Encoding.ASCII.GetBytes("[CDATA[");

    private byte[] _buffer = new byte[32 * 1024];
    private int _length;
    private int _pos;
    private int _tagStart;
    private int _depth;
    private State _state = State.Text;
    private byte _quote;
    private bool _maybeComment;
    private bool _maybeCData;
    private string? _rootName;

    private enum State
    {
        Text,
        TagOpen,
        StartTag,
        EndTag,
        Instruction,
        Bang,
        Comment,
        CData,
        Declaration
    }

    /// <summary>Bytes received but not yet part of a complete unit.</summary>
    public int PendingBytes => _length;

    public List<XmppUnit> Feed(byte[] data, int offset, int count)
    {
        Append(data, offset, count);
        var units = new List<XmppUnit>();

        while (_pos < _length)
        {
            var b = _buffer[_pos];
            switch (_state)
            {
                case State.Text:
                    if (b == '<')
                    {
                        if (_depth == 0 && _pos > 0)
                            units.Add(Take(_pos, XmppUnitKind.Text, null));
                        _tagStart = _pos;
                        _state = State.TagOpen;
                    }

                    break;

                case State.TagOpen:
                    _quote = 0;
                    _maybeComment = _maybeCData = true;
                    _state = b switch
                    {
                        (byte)'/' => State.EndTag,
                        (byte)'?' => State.Instruction,
                        (byte)'!' => State.Bang,
                        _ => State.StartTag
                    };
                    break;

                case State.StartTag:
                    if (_quote != 0)
                    {
                        if (b == _quote)
                            _quote = 0;
                    }
                    else if (b == '"' || b == '\'')
                    {
                        _quote = b;
                    }
                    else if (b == '>')
                    {
                        OnStartTagEnd(units);
                    }

                    break;

                case State.EndTag:
                    if (b == '>')
                        OnEndTagEnd(units);
                    break;

                case State.Instruction:
                    if (b == '>' && _buffer[_pos - 1] == '?' && _pos - 1 > _tagStart + 1)
                        OnMarkupEnd(units);
                    break;

                case State.Bang:
                    OnBangByte(b, units);
                    break;

                case State.Comment:
                    if (b == '>' && _buffer[_pos - 1] == '-' && _buffer[_pos - 2] == '-' && _pos - 2 >= _tagStart + 4)
                        OnMarkupEnd(units);
                    break;

                case State.CData:
                    if (b == '>' && _buffer[_pos - 1] == ']' && _buffer[_pos - 2] == ']' && _pos - 2 >= _tagStart + 9)
                        OnMarkupEnd(units);
                    break;

                case State.Declaration:
                    if (b == '>')
                        OnMarkupEnd(units);
                    break;
            }

            _pos++;
        }

        // Whitespace between stanzas is a keep-alive: pass it on immediately.
        if (_state == State.Text && _depth == 0 && _length > 0)
            units.Add(Take(_length, XmppUnitKind.Text, null));

        return units;
    }

    private void OnStartTagEnd(List<XmppUnit> units)
    {
        _state = State.Text;
        var selfClosing = _buffer[_pos - 1] == '/';

        if (_depth > 0)
        {
            if (!selfClosing)
                _depth++;
            return;
        }

        var name = ReadName(_tagStart + 1);
        if (name == "stream:stream")
            units.Add(Take(_pos + 1, XmppUnitKind.Markup, name));
        else if (selfClosing)
            units.Add(Take(_pos + 1, XmppUnitKind.Stanza, name));
        else
        {
            _rootName = name;
            _depth = 1;
        }
    }

    private void OnEndTagEnd(List<XmppUnit> units)
    {
        _state = State.Text;
        if (_depth == 0)
        {
            // </stream:stream> or something unexpected: pass it through untouched.
            units.Add(Take(_pos + 1, XmppUnitKind.Markup, ReadName(_tagStart + 2)));
            return;
        }

        _depth--;
        if (_depth == 0)
            units.Add(Take(_pos + 1, XmppUnitKind.Stanza, _rootName));
    }

    private void OnMarkupEnd(List<XmppUnit> units)
    {
        _state = State.Text;
        if (_depth == 0)
            units.Add(Take(_pos + 1, XmppUnitKind.Markup, null));
    }

    private void OnBangByte(byte b, List<XmppUnit> units)
    {
        var i = _pos - (_tagStart + 2);

        if (_maybeComment)
        {
            if (i > 1 || b != '-')
                _maybeComment = false;
            else if (i == 1)
            {
                _state = State.Comment;
                return;
            }
        }

        if (_maybeCData)
        {
            if (i >= CDataMarker.Length || b != CDataMarker[i])
                _maybeCData = false;
            else if (i == CDataMarker.Length - 1)
            {
                _state = State.CData;
                return;
            }
        }

        if (!_maybeComment && !_maybeCData)
        {
            _state = State.Declaration;
            if (b == '>')
                OnMarkupEnd(units);
        }
    }

    private string ReadName(int start)
    {
        var end = start;
        while (end < _length)
        {
            var c = _buffer[end];
            if (c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '/' || c == '>')
                break;
            end++;
        }

        return Encoding.UTF8.GetString(_buffer, start, end - start);
    }

    private void Append(byte[] data, int offset, int count)
    {
        if (_length + count > MaxPendingBytes)
            throw new InvalidDataException("Chat stanza is larger than 16 MB; the stream is probably corrupt.");

        if (_length + count > _buffer.Length)
        {
            var bigger = new byte[Math.Max(_buffer.Length * 2, _length + count)];
            Buffer.BlockCopy(_buffer, 0, bigger, 0, _length);
            _buffer = bigger;
        }

        Buffer.BlockCopy(data, offset, _buffer, _length, count);
        _length += count;
    }

    /// <summary>Removes the first <paramref name="count" /> bytes from the buffer as one unit.</summary>
    private XmppUnit Take(int count, XmppUnitKind kind, string? name)
    {
        var bytes = new byte[count];
        Buffer.BlockCopy(_buffer, 0, bytes, 0, count);
        Buffer.BlockCopy(_buffer, count, _buffer, 0, _length - count);
        _length -= count;
        _pos -= count;
        _tagStart -= count;
        return new XmppUnit(kind, bytes, name);
    }
}
