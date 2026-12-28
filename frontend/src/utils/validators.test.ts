import { describe, expect, it } from 'vitest';
import {
  validateBaseCurrency,
  validateEmail,
  validateLoginForm,
  validatePassword,
  validateRegisterForm,
  validateUsername,
} from './validators';

describe('registration validators', () => {
  it('accepts a valid email and rejects empty or malformed values', () => {
    expect(validateEmail('trader@example.com')).toBeNull();
    expect(validateEmail('   ')).toBe('Email jest wymagany.');
    expect(validateEmail('not-an-email')).toBe('Podaj prawidłowy adres email.');
  });

  it('enforces username length and allowed characters', () => {
    expect(validateUsername('trader_01')).toBeNull();
    expect(validateUsername('short')).toBe('Nazwa użytkownika musi mieć od 8 do 50 znaków.');
    expect(validateUsername('invalid name')).toBe(
      'Nazwa użytkownika może zawierać tylko litery, cyfry, myślnik i podkreślenie.'
    );
    expect(validateUsername('a'.repeat(51))).toBe(
      'Nazwa użytkownika musi mieć od 8 do 50 znaków.'
    );
  });

  it('requires documented password character groups and length', () => {
    expect(validatePassword('Secure1!')).toBeNull();
    expect(validatePassword('short')).toBe('Hasło musi mieć od 8 do 128 znaków.');
    expect(validatePassword('lowercase1!')).toContain('co najmniej jedną wielką literę');
    expect(validatePassword('A'.repeat(129) + '1!a')).toBe(
      'Hasło musi mieć od 8 do 128 znaków.'
    );
  });

  it('accepts only uppercase three-letter currency codes', () => {
    expect(validateBaseCurrency('PLN')).toBeNull();
    expect(validateBaseCurrency('pln')).toBe(
      'Kod waluty musi mieć dokładnie 3 znaki (np. PLN, EUR, USD).'
    );
    expect(validateBaseCurrency('PL')).toBe(
      'Kod waluty musi mieć dokładnie 3 znaki (np. PLN, EUR, USD).'
    );
  });

  it('accepts valid registration data and defaults an omitted currency to PLN', () => {
    expect(
      validateRegisterForm({
        username: 'trader_01',
        email: 'trader@example.com',
        firstName: 'Jan',
        lastName: 'Kowalski',
        password: 'Secure1!',
      })
    ).toEqual([]);
  });

  it('reports the fields that make registration data invalid', () => {
    expect(
      validateRegisterForm({
        username: '',
        email: 'invalid',
        firstName: '',
        lastName: '',
        password: 'weak',
        baseCurrency: 'pln',
      }).map(({ field }) => field)
    ).toEqual(['username', 'email', 'password', 'firstName', 'lastName', 'baseCurrency']);
  });
});

describe('login validator', () => {
  it('requires both login fields without duplicating backend credential checks', () => {
    expect(validateLoginForm({ userNameOrEmail: 'trader_01', password: 'x' })).toEqual([]);
    expect(validateLoginForm({ userNameOrEmail: ' ', password: '' })).toEqual([
      { field: 'userNameOrEmail', message: 'Nazwa użytkownika lub email jest wymagana.' },
      { field: 'password', message: 'Hasło jest wymagane.' },
    ]);
  });
});
