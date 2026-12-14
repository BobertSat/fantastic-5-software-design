import { describe, expect, it } from 'vitest';
import { ApiError } from '../../api/client';
import { active, forming, invitation, me, member, rasa } from '../../test/vaultFixtures';
import { activeMembers, isAdmin, memberNames, myStatus, parseEmail, vaultError } from './vaultFormat';

describe('vault formatting', () => {
  it('accepts an e-mail with spaces around it, and nothing that is not one', () => {
    expect(parseEmail(' laura.m@euroglobe.lt ')).toBe('laura.m@euroglobe.lt');
    expect(parseEmail(rasa)).toBeNull();
    expect(parseEmail('laura@')).toBeNull();
    expect(parseEmail('laura m@euroglobe.lt')).toBeNull();
    expect(parseEmail('')).toBeNull();
  });

  it("collects the members' names that the API could read", () => {
    const vault = { ...forming, members: [{ ...member(me, 'Active', 'Admin'), displayName: 'Ona T.' }, { ...member(rasa), displayName: null }] };
    expect(memberNames(vault)).toEqual({ [me]: 'Ona T.' });
    expect(memberNames(undefined)).toEqual({});
  });

  it("works out the user's place in a vault", () => {
    expect(isAdmin(forming, me)).toBe(true);
    expect(isAdmin(invitation, me)).toBe(false);
    expect(myStatus(invitation, me)).toBe('Invited');
    expect(myStatus(forming, 'someone-else')).toBeUndefined();
    expect(activeMembers(forming)).toBe(1);
    expect(activeMembers(active)).toBe(3);
  });

  it('uses a readable text for known codes and the API message otherwise', () => {
    expect(vaultError(new ApiError(403, 'INVALID_TOTP', 'raw'))).toMatch(/That code is not valid/);
    expect(vaultError(new ApiError(422, 'SOMETHING_NEW', 'The API says why.'))).toBe('The API says why.');
    expect(vaultError(new TypeError('Failed to fetch'))).toBe('Cannot reach the server. Is the API running?');
  });
});
