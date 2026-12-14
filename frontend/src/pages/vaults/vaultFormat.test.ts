import { describe, expect, it } from 'vitest';
import { ApiError } from '../../api/client';
import { active, forming, invitation, me, rasa } from '../../test/vaultFixtures';
import { activeMembers, isAdmin, myStatus, parseUserId, vaultError } from './vaultFormat';

describe('vault formatting', () => {
  it('accepts a member id in any case and with spaces around it, and nothing else', () => {
    expect(parseUserId(` ${rasa.toUpperCase()} `)).toBe(rasa);
    expect(parseUserId('22222222222242228222222222222222')).toBeNull();
    expect(parseUserId('rasa@example.test')).toBeNull();
    expect(parseUserId('00000000-0000-0000-0000-000000000000')).toBeNull();
    expect(parseUserId('')).toBeNull();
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
